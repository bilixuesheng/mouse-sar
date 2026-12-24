package top.xueshg.mousesar.core.update

import java.io.File
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.X509EncodedKeySpec
import java.util.Base64
import java.util.concurrent.ExecutorCompletionService
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Release version 主.次.修订, as in the `v1.2.3` release tags. */
data class AppVersion(val major: Int, val minor: Int, val patch: Int) : Comparable<AppVersion> {
    override fun compareTo(other: AppVersion) = compareValuesBy(this, other, { it.major }, { it.minor }, { it.patch })
    override fun toString() = "$major.$minor.$patch"

    companion object {
        /** Parses `1.2.3` or `v1.2.3`. */
        fun parse(text: String): AppVersion {
            val parts = text.trim().trimStart('v', 'V').split('.')
            require(parts.size == 3) { "Not a release version: $text" }
            return AppVersion(parts[0].toInt(), parts[1].toInt(), parts[2].toInt())
        }
    }
}

/** Network access for the [Updater]. The real one is HTTP; tests use a fake. Both methods block and throw on failure. */
interface UpdateTransport {
    /** GETs a small text resource. */
    fun fetchText(url: String): String

    /** Downloads [url] to [dest], overwriting it. [progress] is told how many bytes are there, and of how many (-1: not known). */
    fun download(url: String, dest: File, progress: (done: Long, size: Long) -> Unit)
}

class UpdateFailedException(message: String) : Exception(message)

/** A release on GitHub, and the SHA-256 that its signed list gives for each of its files. */
class Release(val version: AppVersion, val sha256: Map<String, String>)

/**
 * 更新器: checks GitHub Releases for a newer version and downloads a release asset from GitHub or a mirror, whichever
 * answers first; from the next one if that gives something else than the release has. All of it also works through a mirror
 * alone, and none has to be trusted: the release's list of files is signed. Blocking: call it off the main thread.
 *
 * @param mirrors mirror URL prefixes (the GitHub URL is appended); null = [BUILT_IN_MIRRORS].
 * @param key the public key that the list is signed for (PEM).
 */
class Updater(private val transport: UpdateTransport, mirrors: List<String>? = null, private val key: String = releaseKey()) {
    private val sources = (listOf(DIRECT) + (mirrors ?: BUILT_IN_MIRRORS).map(::normalizeMirror)).distinct()

    /** The latest release if it is newer than [current], else null. */
    fun checkForUpdate(current: AppVersion): Release? {
        var latest: Release? = null
        var forged = false
        var until = Long.MAX_VALUE
        asked({ source ->
            val list = transport.fetchText(source + LATEST_LIST)
            list to transport.fetchText(source + LATEST_LIST + SIGNATURE_SUFFIX)
        }) { next ->
            while (true) {
                val (list, signature) = (next(until - System.nanoTime()) ?: break).second
                if (!isSigned(list, signature)) {
                    // Something else than a list, such as the error page of a mirror, is no forgery.
                    forged = forged || "MouseSar-" in list
                    continue
                }
                val release = read(list)
                // A mirror may still have an older one, so the others get a little longer.
                if (latest == null) until = System.nanoTime() + PATIENCE_NS
                if (latest.let { it == null || release.version > it.version }) latest = release
            }
        }
        val release = latest ?: throw UpdateFailedException(
            if (forged) "收到的发布清单签名不对，没有采用。" else "连不上 GitHub，镜像也都连不上。可以换一个更新镜像再试。",
        )
        return release.takeIf { it.version > current }
    }

    /**
     * Downloads [assetName] of [release] to [dest] and returns the URL it came from.
     * Throws [UpdateFailedException] if no source gives the right file (it is then not left behind).
     * [progress] starts anew with each source that is tried.
     */
    fun download(release: Release, assetName: String, dest: File, progress: (done: Long, size: Long) -> Unit = { _, _ -> }): String {
        val expected = release.sha256[assetName] ?: throw UpdateFailedException("版本 ${release.version} 里没有 $assetName。")
        val root = "https://github.com/$REPO/releases/download/v${release.version}/"
        val failures = mutableListOf<String>()
        // 测速: a small file through every source at once. Those that do not answer are not waited for while another works.
        asked({ source -> transport.fetchText(source + root + LIST_ASSET) }) { next ->
            while (true) {
                val source = (next(Long.MAX_VALUE) ?: break).first
                val url = source + root + assetName
                try {
                    transport.download(url, dest, progress)
                    if (sha256Hex(dest) == expected) return url
                    failures += "${sourceName(source)}：SHA256 校验失败"
                } catch (e: Exception) {
                    failures += "${sourceName(source)}：${e.message}"
                }
                dest.delete()
            }
        }
        throw UpdateFailedException(
            if (failures.isEmpty()) "GitHub 和所有镜像都连不上。" else "所有来源都下载失败：\n" + failures.joinToString("\n"),
        )
    }

    /**
     * Asks every source at once. [use] gets a function that waits, at most so many nanoseconds, for the next one that answers
     * and gives it with its answer; null when no more will come, or none in time.
     */
    private inline fun <T : Any, R> asked(crossinline ask: (String) -> T, use: ((Long) -> Pair<String, T>?) -> R): R {
        val pool = Executors.newFixedThreadPool(sources.size)
        try {
            val answers = ExecutorCompletionService<Pair<String, T>?>(pool)
            for (source in sources) answers.submit { runCatching { source to ask(source) }.getOrNull() }
            var left = sources.size
            return use { nanos ->
                var answer: Pair<String, T>? = null
                while (answer == null && left > 0) {
                    val done = answers.poll(nanos, TimeUnit.NANOSECONDS) ?: break
                    left--
                    answer = done.get()
                }
                answer
            }
        } finally {
            pool.shutdownNow()
        }
    }

    private fun isSigned(list: String, signature: String): Boolean = runCatching {
        val der = Base64.getMimeDecoder().decode(key.lines().filterNot { it.startsWith("-----") }.joinToString(""))
        Signature.getInstance("SHA256withRSA").run {
            initVerify(KeyFactory.getInstance("RSA").generatePublic(X509EncodedKeySpec(der)))
            update(list.toByteArray())
            verify(Base64.getDecoder().decode(signature.trim()))
        }
    }.getOrDefault(false)

    /** The names of its files say which version it is, so that the signature covers that too. */
    private fun read(list: String): Release {
        val files = parseSha256Sums(list)
        return Release(AppVersion.parse(files.keys.firstNotNullOf { FILE_OF_RELEASE.find(it)?.groupValues?.get(1) }), files)
    }

    companion object {
        const val REPO = "bilixuesheng/mouse-sar"
        const val LIST_ASSET = "SHA256SUMS.txt"
        const val LATEST_LIST = "https://github.com/$REPO/releases/latest/download/$LIST_ASSET"

        /** After the URL of the list: that of its signature (RSA with SHA-256, in Base64). */
        const val SIGNATURE_SUFFIX = ".sig"

        /** Public GitHub download accelerators, used unless the user sets their own list. */
        val BUILT_IN_MIRRORS = listOf(
            "https://gh-proxy.com/",
            "https://gh-proxy.org/",
            "https://cdn.gh-proxy.org/",
            "https://edgeone.gh-proxy.org/",
            "https://hk.gh-proxy.org/",
            "https://gh.monlor.com/",
            "https://gitproxy.mrhjx.cn/",
            "https://fastgit.cc/",
            "https://github.ednovas.xyz/",
            "https://ghproxy.monkeyray.net/",
            "https://gh.nxnow.top/",
            "https://ghfile.geekertao.top/",
            "https://ghproxy.net/",
        )

        private const val DIRECT = ""
        private const val PATIENCE_NS = 2_000_000_000L
        private val FILE_OF_RELEASE = Regex("""^MouseSar-(\d+\.\d+\.\d+)-""")

        /** protocol/release-key.pem: the public half of the key that the APK is signed with. */
        private fun releaseKey() = Updater::class.java.getResource("/release-key.pem")!!.readText()

        /** The 手机端 asset name of a release, as produced by the release pipeline. */
        fun apkAssetName(version: AppVersion) = "MouseSar-$version-android.apk"

        private fun normalizeMirror(mirror: String) = mirror.trim().let { if (it.isEmpty() || it.endsWith('/')) it else "$it/" }

        private fun sourceName(source: String) = if (source == DIRECT) "GitHub 直连" else source

        /** Parses SHA256SUMS.txt (`sha256sum` format: `<hex>  <file name>` per line). */
        private fun parseSha256Sums(text: String): Map<String, String> =
            text.lines().mapNotNull { line ->
                val parts = line.trim().split(Regex("\\s+"), limit = 2)
                if (parts.size == 2) parts[1].trim().trimStart('*') to parts[0].lowercase() else null
            }.toMap()

        private fun sha256Hex(file: File): String {
            val digest = MessageDigest.getInstance("SHA-256")
            file.inputStream().use { input ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    val n = input.read(buffer)
                    if (n < 0) break
                    digest.update(buffer, 0, n)
                }
            }
            return digest.digest().joinToString("") { "%02x".format(it) }
        }
    }
}
