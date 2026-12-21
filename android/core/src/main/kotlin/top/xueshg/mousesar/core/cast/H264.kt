package top.xueshg.mousesar.core.cast

/** Just enough H.264 for the decoder: finding the parameter sets in an Annex B access unit. */
object H264 {
    private const val NAL_SPS = 7
    private const val NAL_PPS = 8

    /** The NAL units of an Annex B access unit, without their start codes. */
    fun nalUnits(accessUnit: ByteArray): List<ByteArray> {
        val starts = mutableListOf<Pair<Int, Int>>() // (start code position, payload position)
        var i = 0
        while (i + 3 <= accessUnit.size) {
            if (accessUnit[i].toInt() == 0 && accessUnit[i + 1].toInt() == 0) {
                if (accessUnit[i + 2].toInt() == 1) {
                    starts += i to i + 3
                    i += 3
                    continue
                }
                if (i + 4 <= accessUnit.size && accessUnit[i + 2].toInt() == 0 && accessUnit[i + 3].toInt() == 1) {
                    starts += i to i + 4
                    i += 4
                    continue
                }
            }
            i++
        }
        return starts.mapIndexed { n, (_, payload) ->
            val end = if (n + 1 < starts.size) starts[n + 1].first else accessUnit.size
            accessUnit.copyOfRange(payload, end)
        }.filter { it.isNotEmpty() }
    }

    /**
     * SPS and PPS of a keyframe as MediaCodec's "csd-0" and "csd-1" (each with a 4-byte start code), or null if the
     * access unit lacks either.
     */
    fun parameterSets(accessUnit: ByteArray): Pair<ByteArray, ByteArray>? {
        val units = nalUnits(accessUnit)
        val sps = units.firstOrNull { (it[0].toInt() and 0x1F) == NAL_SPS } ?: return null
        val pps = units.firstOrNull { (it[0].toInt() and 0x1F) == NAL_PPS } ?: return null
        val startCode = byteArrayOf(0, 0, 0, 1)
        return (startCode + sps) to (startCode + pps)
    }
}
