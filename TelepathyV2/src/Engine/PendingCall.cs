using System;
using System.Globalization;
using TaleWorlds.Library;

namespace TelepathyV2
{
    internal sealed class PendingCall
    {
        // These values are written to the save record. Keep their order when adding a leg.
        private enum FlightLeg { Direct, Outbound, Return, Delivered }
        private static readonly CultureInfo SaveCulture = CultureInfo.InvariantCulture;
        private FlightLeg _leg;
        private Vec2 _position;
        private double _lastFlightHour;
        private readonly double _readyHour;
        private readonly double _expiryHour;
        private readonly int _speed;

        public string HeroId { get; }
        public int Cost { get; }
        public bool IsPigeon => _leg != FlightLeg.Direct;
        public bool HasArrived => _leg == FlightLeg.Direct || _leg == FlightLeg.Delivered;

        private PendingCall(string heroId, int cost, FlightLeg leg, Vec2 position, int speed, double readyHour, double lastFlightHour, double expiryHour)
        {
            HeroId = heroId;
            Cost = cost;
            _leg = leg;
            _position = position;
            _speed = speed;
            _readyHour = readyHour;
            _lastFlightHour = lastFlightHour;
            _expiryHour = expiryHour;
        }

        public static PendingCall Direct(string heroId, double now, int delay)
        {
            return new PendingCall(heroId, 0, FlightLeg.Direct, Vec2.Zero, 0, now + delay, now, now);
        }

        public static PendingCall Pigeon(string heroId, double now, int delay, int cost, int speed, Vec2 playerPosition, Vec2 heroPosition)
        {
            // One campaign week plus extra time for long routes and moving parties.
            double expiry = now + Math.Max(delay, 168 + 4 * Distance(playerPosition, heroPosition) / speed);
            return new PendingCall(heroId, cost, FlightLeg.Outbound, playerPosition, speed, now + delay, now, expiry);
        }

        public bool IsReady(double now) => HasArrived && now >= _readyHour;
        public bool HasExpired(double now) => !HasArrived && now >= _expiryHour;

        public void Advance(double now, Vec2? heroPosition, Vec2? playerPosition)
        {
            if (HasArrived || now <= _lastFlightHour)
                return;

            double budget = (now - _lastFlightHour) * _speed;

            _lastFlightHour = now;

            // The return leg can use any distance left over from this tick.
            if (_leg == FlightLeg.Outbound && Reach(heroPosition, ref budget))
                _leg = FlightLeg.Return;

            if (_leg == FlightLeg.Return && Reach(playerPosition, ref budget))
                _leg = FlightLeg.Delivered;
        }

        private bool Reach(Vec2? target, ref double budget)
        {
            // A missing position leaves the pigeon in flight until it has a target or expires.
            if (!target.HasValue)
                return false;

            Vec2 destination = target.Value;
            double distance = Distance(_position, destination);

            if (distance <= budget)
            {
                budget -= distance;
                _position = destination;

                return true;
            }

            double fraction = budget / distance;

            _position = new Vec2(
                (float)(_position.X + ((double)destination.X - _position.X) * fraction),
                (float)(_position.Y + ((double)destination.Y - _position.Y) * fraction));

            return false;
        }

        internal static double Distance(Vec2 first, Vec2 second)
        {
            double x = (double)first.X - second.X;
            double y = (double)first.Y - second.Y;

            return Math.Sqrt(x * x + y * y);
        }

        internal static int Quote(double distance, int minimum, float multiplier, float perUnit)
        {
            minimum = Math.Max(0, Math.Min(100000, minimum));

            if (float.IsNaN(multiplier) || float.IsNaN(perUnit))
                return minimum;

            double scaled = distance * Math.Max(0, Math.Min(100, multiplier)) * Math.Max(0, Math.Min(100000, perUnit));

            return (int)Math.Max(minimum, Math.Min(int.MaxValue, scaled));
        }

        public string Save()
        {
            return string.Join("|", Uri.EscapeDataString(HeroId), Cost.ToString(SaveCulture),
                ((int)_leg).ToString(SaveCulture), _position.X.ToString("R", SaveCulture),
                _position.Y.ToString("R", SaveCulture), _speed.ToString(SaveCulture),
                _readyHour.ToString("R", SaveCulture), _lastFlightHour.ToString("R", SaveCulture),
                _expiryHour.ToString("R", SaveCulture));
        }

        public static PendingCall Load(string record)
        {
            string[] value = record.Split('|');
            if (value.Length != 9 || string.IsNullOrEmpty(value[0]) ||
                !int.TryParse(value[1], NumberStyles.None, SaveCulture, out int cost) ||
                !int.TryParse(value[2], NumberStyles.None, SaveCulture, out int leg) || leg > (int)FlightLeg.Delivered ||
                !float.TryParse(value[3], NumberStyles.Float, SaveCulture, out float x) ||
                !float.TryParse(value[4], NumberStyles.Float, SaveCulture, out float y) ||
                float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y) ||
                !int.TryParse(value[5], NumberStyles.None, SaveCulture, out int speed) || speed > 300 ||
                !TryReadHour(value[6], out double ready) || !TryReadHour(value[7], out double last) ||
                !TryReadHour(value[8], out double expiry) ||
                (leg == (int)FlightLeg.Direct ? speed != 0 || cost != 0 : speed == 0 || expiry < ready))
                return null;

            return new PendingCall(Uri.UnescapeDataString(value[0]), cost, (FlightLeg)leg, new Vec2(x, y), speed, ready, last, expiry);
        }

        private static bool TryReadHour(string value, out double hour)
        {
            return double.TryParse(value, NumberStyles.Float, SaveCulture, out hour) && hour >= 0 && !double.IsInfinity(hour);
        }
    }
}
