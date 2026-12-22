package top.xueshg.mousesar.core.update

import java.io.File
import java.io.FileNotFoundException
import java.security.MessageDigest
import java.util.concurrent.Callable
import java.util.concurrent.Executors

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

class TimedText(val body: String, val elapsedMs: Long)

/** Network access for the [Updater]. The real one is HTTP; tests use a fake. Both methods block and throw on failure. */
interface UpdateTransport {
    /** GETs a small text resource and says how long it took (the 测速 result). [FileNotFoundException] when it is not there. */
    fun fetchText(url: String): TimedText

    /** Downloads [url] to [dest], overwriting it. */
    fun download(url: String, dest: File)
}

class UpdateFailedException(message: String) : Exception(message)

/**
 * 更新器: checks GitHub Releases for a newer version and downloads a release asset from the fastest
 * of GitHub 直连 and the mirrors, verified against the release's SHA256SUMS.txt; a source whose file
 * fails verification is dropped for the next fastest. Blocking: call it off the main thread.
 *
 * @param mirrors mirror URL prefixes (the GitHub URL is appended); null = [BUILT_IN_MIRRORS].
 */
class Updater(private val transport: UpdateTransport, mirrors: List<String>? = null) {
    private val sources = (listOf(DIRECT) + (mirrors ?: BUILT_IN_MIRRORS).map(::normalizeMirror)).distinct()

    /** The latest release version if it is newer than [current], else null. */
    fun checkForUpdate(current: AppVersion): AppVersion? {
        val json = try {
            transport.fetchText(LATEST_RELEASE_API).body
        } catch (e: FileNotFoundException) {
            throw UpdateFailedException("Mouse SAR 还没有发布过正式版本，暂时没有可更新的。")
        }
        // tag_name occurs once in a release object, so a full JSON parser is not needed.
        val tag = Regex(""""tag_name"\s*:\s*"([^"]+)"""").find(json)?.groupValues?.get(1)
            ?: throw UpdateFailedException("GitHub 返回的版本信息无法识别。")
        return AppVersion.parse(tag).takeIf { it > current }
    }

    /**
     * Downloads [assetName] of release [version] to [dest] and returns the URL it came from.
     * Throws [UpdateFailedException] if no source gives a file matching SHA256SUMS.txt
     * (the file is then not left behind).
     */
    fun download(version: AppVersion, assetName: String, dest: File): String {
        val release = "https://github.com/$REPO/releases/download/v$version/"

        // 测速: fetch the small SHA256SUMS.txt through every source at once; it is needed anyway.
        val pool = Executors.newFixedThreadPool(sources.size)
        val probes = try {
            pool.invokeAll(sources.map { source -> Callable { source to runCatching { transport.fetchText(source + release + CHECKSUMS_ASSET) }.getOrNull() } })
                .map { it.get() }
        } finally {
            pool.shutdown()
        }
        val ranked = probes.filter { it.second != null }.sortedBy { it.second!!.elapsedMs }
        if (ranked.isEmpty()) throw UpdateFailedException("GitHub 和所有镜像都连不上。")

        // Prefer GitHub's own checksums: a mirror could tamper with both the file and its checksum.
        val sums = (probes.first { it.first == DIRECT }.second ?: ranked.first().second!!).body
        val expected = parseSha256Sums(sums)[assetName]
            ?: throw UpdateFailedException("SHA256SUMS.txt 里没有 $assetName。")

        val failures = mutableListOf<String>()
        for ((source, _) in ranked) {
            val url = source + release + assetName
            try {
                transport.download(url, dest)
                if (sha256Hex(dest) == expected) return url
                failures += "${sourceName(source)}：SHA256 校验失败"
            } catch (e: Exception) {
                failures += "${sourceName(source)}：${e.message}"
            }
            dest.delete()
        }
        throw UpdateFailedException("所有来源都下载失败：\n" + failures.joinToString("\n"))
    }

    companion object {
        const val REPO = "bilixuesheng/mouse-sar"
        const val LATEST_RELEASE_API = "https://api.github.com/repos/$REPO/releases/latest"
        const val CHECKSUMS_ASSET = "SHA256SUMS.txt"

        /** Public GitHub download accelerators, used unless the user sets their own list. */
        val BUILT_IN_MIRRORS = listOf("https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/")

        private const val DIRECT = ""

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
