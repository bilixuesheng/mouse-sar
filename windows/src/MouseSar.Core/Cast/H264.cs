namespace MouseSar.Core.Cast;

/// <summary>
/// Just enough H.264 for the video sender: finding NAL units in Annex B access units, telling keyframes (IDR) apart,
/// and making sure every keyframe carries its SPS and PPS, so a 手机端 that joins or recovers mid-stream can start
/// decoding from any keyframe. Encoders differ: some repeat the parameter sets before every IDR, some only send them
/// once, some only in the media type.
/// </summary>
public sealed class H264ParameterSets
{
    private const int NalIdr = 5, NalSps = 7, NalPps = 8;
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    private byte[]? _sps;
    private byte[]? _pps;

    /// <summary>Whether SPS and PPS are known.</summary>
    public bool Known => _sps is not null && _pps is not null;

    /// <summary>Learns SPS/PPS from Annex B data (e.g. the encoder's MF_MT_MPEG_SEQUENCE_HEADER).</summary>
    public void Learn(ReadOnlySpan<byte> annexB)
    {
        foreach (var nal in NalUnits(annexB))
        {
            if (nal.Length == 0) continue;
            switch (nal.Span[0] & 0x1F)
            {
                case NalSps: _sps = nal.ToArray(); break;
                case NalPps: _pps = nal.ToArray(); break;
            }
        }
    }

    /// <summary>
    /// Inspects one access unit: whether it is a keyframe (has an IDR slice), learning any SPS/PPS in it, and a copy
    /// with the known SPS/PPS put in front when it is a keyframe without them.
    /// </summary>
    public (byte[] Data, bool Keyframe) Prepare(byte[] accessUnit)
    {
        var types = NalUnits(accessUnit).Where(n => n.Length > 0).Select(n => n.Span[0] & 0x1F).ToList();
        Learn(accessUnit);
        var keyframe = types.Contains(NalIdr);
        if (!keyframe || (types.Contains(NalSps) && types.Contains(NalPps)) || !Known) return (accessUnit, keyframe);
        return ([.. StartCode, .. _sps!, .. StartCode, .. _pps!, .. accessUnit], true);
    }

    /// <summary>The NAL units of Annex B data, without their 3- or 4-byte start codes.</summary>
    public static List<ReadOnlyMemory<byte>> NalUnits(ReadOnlySpan<byte> data) => NalUnits(data.ToArray());

    private static List<ReadOnlyMemory<byte>> NalUnits(byte[] data)
    {
        var starts = new List<(int Code, int Payload)>();
        for (var i = 0; i + 3 <= data.Length; i++)
        {
            if (data[i] != 0 || data[i + 1] != 0) continue;
            if (data[i + 2] == 1) { starts.Add((i, i + 3)); i += 2; }
            else if (i + 4 <= data.Length && data[i + 2] == 0 && data[i + 3] == 1) { starts.Add((i, i + 4)); i += 3; }
        }
        var units = new List<ReadOnlyMemory<byte>>();
        for (var n = 0; n < starts.Count; n++)
        {
            var end = n + 1 < starts.Count ? starts[n + 1].Code : data.Length;
            units.Add(data.AsMemory(starts[n].Payload, end - starts[n].Payload));
        }
        return units;
    }
}
