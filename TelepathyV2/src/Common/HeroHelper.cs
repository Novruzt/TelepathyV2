using MCM.Abstractions.Base.Global;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace TelepathyV2
{
    internal static class HeroHelper
    {
        private static readonly TelepathySettings Defaults = new TelepathySettings();

        internal static TelepathySettings Settings => GlobalSettings<TelepathySettings>.Instance ?? Defaults;

        internal static Vec2? TryGetHeroPosition(Hero hero)
        {
            // GetMapPoint also covers heroes staying in a settlement without a party.
            var point = hero?.GetMapPoint();
            if (point == null)
                return null;

            Vec2 position = point.Position.ToVec2();

            return position.IsValid && !float.IsNaN(position.X) && !float.IsNaN(position.Y) && !float.IsInfinity(position.X) && !float.IsInfinity(position.Y) ? position : (Vec2?)null;
        }

        internal static bool IsBusy(Hero hero)
        {
            // A prisoner travels with their captor. Use that party for the battle check.
            var party = hero.IsPrisoner ? hero.PartyBelongedToAsPrisoner?.MobileParty : hero.PartyBelongedTo;

            return party?.MapEvent != null || party?.SiegeEvent != null || hero.CurrentSettlement?.SiegeEvent != null;
        }

        internal static Settlement GetClosestSettlement(Hero hero)
        {
            if (hero?.CurrentSettlement != null)
                return hero.CurrentSettlement;

            var position = TryGetHeroPosition(hero);

            if (!position.HasValue)
                return null;

            Settlement best = null;
            double bestDistance = double.PositiveInfinity;

            foreach (Settlement settlement in Settlement.All)
            {
                if (!settlement.IsTown && !settlement.IsCastle && !settlement.IsVillage)
                    continue;

                double distance = PendingCall.Distance(position.Value, settlement.Position.ToVec2());

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = settlement;
                }
            }

            return best;
        }
    }
}
