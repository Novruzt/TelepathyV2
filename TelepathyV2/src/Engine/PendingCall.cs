using System;
using TaleWorlds.Library;

namespace TelepathyV2
{
    internal sealed class PendingCall
    {
        // These values are written to the save record. Keep their order when adding a leg.
        internal enum FlightLeg { Direct = 0, Outbound = 1, Return = 2, Delivered = 3 }

        internal FlightLeg Leg { get; private set; }
        internal Vec2 Position { get; private set; }
        internal double LastFlightHour { get; private set; }
        internal double ReadyHour { get; }
        internal double ExpiryHour { get; }
        internal int Speed { get; }

        public string HeroId { get; }
        public int Cost { get; }
        public bool IsPigeon => Leg != FlightLeg.Direct;
        public bool HasArrived => Leg == FlightLeg.Direct || Leg == FlightLeg.Delivered;

        internal PendingCall(string heroId, int cost, FlightLeg leg, Vec2 position, int speed, double readyHour, double lastFlightHour, double expiryHour)
        {
            HeroId = heroId;
            Cost = cost;
            Leg = leg;
            Position = position;
            Speed = speed;
            ReadyHour = readyHour;
            LastFlightHour = lastFlightHour;
            ExpiryHour = expiryHour;
        }

        public static PendingCall Direct(string heroId, double now, int delay)
        {
            return new PendingCall(heroId, 0, FlightLeg.Direct, Vec2.Zero, 0, now + delay, now, now);
        }

        public static PendingCall Pigeon(string heroId, double now, int delay, int cost, int speed, Vec2 playerPosition, Vec2 heroPosition)
        {
            // One campaign week plus extra time for long routes and moving parties.
            double expiry = now + Math.Max(delay, 168 + 4 * MapDistance.Between(playerPosition, heroPosition) / speed);
            return new PendingCall(heroId, cost, FlightLeg.Outbound, playerPosition, speed, now + delay, now, expiry);
        }

        public bool IsReady(double now) => HasArrived && now >= ReadyHour;
        public bool HasExpired(double now) => !HasArrived && now >= ExpiryHour;

        public void Advance(double now, Vec2? heroPosition, Vec2? playerPosition)
        {
            if (HasArrived || now <= LastFlightHour)
                return;

            double budget = (now - LastFlightHour) * Speed;

            LastFlightHour = now;

            // The return leg can use any distance left over from this tick.
            if (Leg == FlightLeg.Outbound && Reach(heroPosition, ref budget))
                Leg = FlightLeg.Return;

            if (Leg == FlightLeg.Return && Reach(playerPosition, ref budget))
                Leg = FlightLeg.Delivered;
        }

        private bool Reach(Vec2? target, ref double budget)
        {
            // A missing position leaves the pigeon in flight until it has a target or expires.
            if (!target.HasValue)
                return false;

            Vec2 destination = target.Value;
            double distance = MapDistance.Between(Position, destination);

            if (distance <= budget)
            {
                budget -= distance;
                Position = destination;

                return true;
            }

            double fraction = budget / distance;

            Position = new Vec2(
                (float)(Position.X + ((double)destination.X - Position.X) * fraction),
                (float)(Position.Y + ((double)destination.Y - Position.Y) * fraction));

            return false;
        }
    }
}
