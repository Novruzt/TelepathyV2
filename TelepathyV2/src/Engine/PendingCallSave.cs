using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace TelepathyV2
{
    internal static class PendingCallSave
    {
        private const string QueueSaveKey = "TelepathyV2.PendingCalls.v1";
        private static readonly CultureInfo SaveCulture = CultureInfo.InvariantCulture;

        internal static void SyncData(IDataStore dataStore, List<PendingCall> queue)
        {
            // The old static queue was lost on reload. Save the requests as plain text
            // so a pending call never makes the save depend on TelepathyV2 types.
            string saved = dataStore.IsSaving && queue.Count > 0 ? string.Join("\n", queue.Select(Write)) : null;

            dataStore.SyncData(QueueSaveKey, ref saved);

            if (!dataStore.IsLoading)
                return;

            queue.Clear();

            if (string.IsNullOrEmpty(saved))
                return;

            var heroIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (string record in saved.Split('\n'))
            {
                PendingCall call = Read(record);

                if (call != null && heroIds.Add(call.HeroId))
                    queue.Add(call);
            }
        }

        private static string Write(PendingCall call)
        {
            return string.Join("|", Uri.EscapeDataString(call.HeroId), call.Cost.ToString(SaveCulture),
                ((int)call.Leg).ToString(SaveCulture), call.Position.X.ToString("R", SaveCulture),
                call.Position.Y.ToString("R", SaveCulture), call.Speed.ToString(SaveCulture),
                call.ReadyHour.ToString("R", SaveCulture), call.LastFlightHour.ToString("R", SaveCulture),
                call.ExpiryHour.ToString("R", SaveCulture));
        }

        private static PendingCall Read(string record)
        {
            string[] value = record.Split('|');
            if (value.Length != 9 || string.IsNullOrEmpty(value[0]) ||
                !int.TryParse(value[1], NumberStyles.None, SaveCulture, out int cost) ||
                !int.TryParse(value[2], NumberStyles.None, SaveCulture, out int leg) || leg > (int)PendingCall.FlightLeg.Delivered ||
                !float.TryParse(value[3], NumberStyles.Float, SaveCulture, out float x) ||
                !float.TryParse(value[4], NumberStyles.Float, SaveCulture, out float y) ||
                float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y) ||
                !int.TryParse(value[5], NumberStyles.None, SaveCulture, out int speed) || speed > 300 ||
                !TryReadHour(value[6], out double ready) || !TryReadHour(value[7], out double last) ||
                !TryReadHour(value[8], out double expiry) ||
                (leg == (int)PendingCall.FlightLeg.Direct ? speed != 0 || cost != 0 : speed == 0 || expiry < ready))
                return null;

            return new PendingCall(Uri.UnescapeDataString(value[0]), cost, (PendingCall.FlightLeg)leg, new Vec2(x, y), speed, ready, last, expiry);
        }

        private static bool TryReadHour(string value, out double hour)
        {
            return double.TryParse(value, NumberStyles.Float, SaveCulture, out hour) && hour >= 0 && !double.IsInfinity(hour);
        }
    }
}
