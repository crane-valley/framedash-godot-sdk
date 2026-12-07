#nullable enable

namespace Framedash
{
    // Serializing a whole drained backlog in one frame stalled the main thread, so each async
    // flush takes only a leading chunk bounded by an estimate of its serialized size.
    internal static class FlushChunkPolicy
    {
        // Measured event shapes estimate at 3.4-10x their gzip size, so 2x the cap fits first time.
        private const long EstimateBytesPerPayloadByte = 2;

        private const int EventBaseByteEstimate = 256;
        private const int MapEntryOverheadBytes = 8;
        private const int MetricEntryByteEstimate = 16;
        // string.Length counts UTF-16 units; protobuf writes UTF-8, at most 3 bytes per unit.
        private const int Utf8BytesPerUtf16Unit = 3;

        public static long BudgetBytes(int maxPayloadBytes)
        {
            return (maxPayloadBytes > 0 ? maxPayloadBytes : 1) * EstimateBytesPerPayloadByte;
        }

        public static long EstimateEventBytes(in TelemetryEvent e)
        {
            long total = EventBaseByteEstimate
                + (long)Utf8BytesPerUtf16Unit * (Length(e.EventName) + Length(e.SessionId) + Length(e.PlayerId)
                    + Length(e.MapId) + Length(e.BuildId) + Length(e.Platform) + Length(e.EngineVersion));
            var attributes = e.Attributes;
            if (attributes != null)
            {
                for (int a = 0; a < attributes.Count; a++)
                {
                    total += (long)Utf8BytesPerUtf16Unit * (Length(attributes[a].Key) + Length(attributes[a].Value))
                        + MapEntryOverheadBytes;
                }
            }
            var metrics = e.Metrics;
            if (metrics != null)
            {
                for (int m = 0; m < metrics.Count; m++)
                {
                    total += (long)Utf8BytesPerUtf16Unit * Length(metrics[m].Key) + MetricEntryByteEstimate;
                }
            }
            return total;
        }

        // An oversized lone event must still leave the buffer, or it would block it forever.
        public static int LeadingCount(TelemetryEvent[] ring, int head, int count, long budgetBytes)
        {
            long total = 0;
            int taken = 0;
            while (taken < count)
            {
                long next = EstimateEventBytes(ring[(head + taken) % ring.Length]);
                if (taken > 0 && total + next > budgetBytes) break;
                total += next;
                taken++;
            }
            return taken;
        }

        private static int Length(string? value) => value != null ? value.Length : 0;
    }
}
