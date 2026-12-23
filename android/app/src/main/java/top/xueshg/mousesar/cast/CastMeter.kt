package top.xueshg.mousesar.cast

/** Counts what a 投屏 brings and how long this phone takes with it. Pictures arrive on one thread and are shown on another. */
internal class CastMeter(private val clock: () -> Long = System::nanoTime) {
    /** Since the reading before: pictures shown and megabits received per second, and how long decoding one took (median). */
    data class Reading(val picturesPerSecond: Int, val megabitsPerSecond: Float, val decodeMillis: Float?)

    /** When each picture came, by its time in the video. */
    private val arrived = object : LinkedHashMap<Long, Long>() {
        // A decoder may leave some out.
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Long, Long>) = size > MOST_WAITING
    }
    private val decoding = ArrayList<Long>()
    private var pictures = 0
    private var bytes = 0L
    private var since = clock()

    @Synchronized
    fun arrived(ptsMicros: Long, size: Int) {
        bytes += size
        arrived[ptsMicros] = clock()
    }

    @Synchronized
    fun shown(ptsMicros: Long) {
        pictures++
        decoding += clock() - (arrived.remove(ptsMicros) ?: return)
    }

    @Synchronized
    fun read(): Reading {
        val now = clock()
        val seconds = (now - since).coerceAtLeast(1) / 1e9f
        val reading = Reading(
            Math.round(pictures / seconds), bytes * 8 / 1e6f / seconds, decoding.sorted().getOrNull(decoding.size / 2)?.let { it / 1e6f },
        )
        since = now
        pictures = 0
        bytes = 0
        decoding.clear()
        return reading
    }

    private companion object {
        const val MOST_WAITING = 120
    }
}
