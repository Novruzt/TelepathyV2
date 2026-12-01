using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    internal static class CallRequestRules
    {
        internal static RequestStatus DescribeQueued(PendingCall queued, double now)
        {
            TextObject status = queued.IsReady(now)
                ? new TextObject("{=TPV2_Ready}Ready. Return to the campaign map when free.")
                : queued.HasArrived
                    ? new TextObject("{=TPV2_Delay}Waiting for the minimum delay.")
                    : new TextObject("{=TPV2_InFlight}Pigeon in flight.");

            return new RequestStatus(status, queued.Cost, enabled: true, queued: true);
        }

        internal static RequestStatus Evaluate(Hero hero, Hero activeHero, TelepathySettings settings, out Vec2 playerPosition, out Vec2 heroPosition)
        {
            playerPosition = heroPosition = Vec2.Zero;

            if (hero == null)
                return default;

            Hero player = HeroHelper.PlayerHero;
            if (player == null || hero == player)
                return default;

            TextObject restriction = GetRestriction(hero, settings, settings.PigeonPostMode);

            if (restriction != null)
                return new RequestStatus(restriction);

            if (activeHero == hero)
                return new RequestStatus(new TextObject("{=TPV2_AlreadySpeaking}Conversation in progress."));

            if (HeroHelper.IsBusy(hero))
                return new RequestStatus(new TextObject("{=TPV2_TargetBusy}This hero is in a battle or siege."));

            int cost = 0;

            if (settings.PigeonPostMode)
            {
                Vec2? source = HeroHelper.TryGetHeroPosition(player);
                Vec2? target = HeroHelper.TryGetHeroPosition(hero);

                if (!source.HasValue || !target.HasValue)
                    return new RequestStatus(new TextObject("{=TPV2_NoPigeonRoute}The pigeon needs a known location at both ends."));

                playerPosition = source.Value;
                heroPosition = target.Value;

                if (settings.PigeonCostsMoney)
                {
                    cost = Quote(MapDistance.Between(playerPosition, heroPosition), settings.PigeonBaseCost, settings.PigeonDistanceMultiplier, settings.CostPerDistance);

                    if (player.Gold < cost)
                        return new RequestStatus(NotEnoughGold(cost), cost);
                }
            }

            return new RequestStatus(null, cost, enabled: true);
        }

        internal static PendingCall CreateCall(Hero hero, double now, TelepathySettings settings, int cost, Vec2 playerPosition, Vec2 heroPosition)
        {
            int delay = Math.Max(0, Math.Min(168, settings.MinDelayHours));

            return settings.PigeonPostMode
                ? PendingCall.Pigeon(hero.StringId, now, delay, cost,
                    Math.Max(1, Math.Min(300, settings.PigeonSpeedPerHour)), playerPosition, heroPosition)
                : PendingCall.Direct(hero.StringId, now, delay);
        }

        internal static TextObject GetRestriction(Hero hero, TelepathySettings settings, bool pigeon)
        {
            Hero player = HeroHelper.PlayerHero;

            if (hero == null || hero == player || hero.IsDead || hero.IsDisabled || hero.CharacterObject == null ||
                player == null || player.IsDead)
                return new TextObject("{=TPV2_HeroUnavailable}This hero is unavailable.");

            if (hero.IsPrisoner && settings.PreventTalkingToPrisoners)
                return new TextObject("{=TPV2_PrisonerRule}The prisoner restriction prevents this conversation.");

            if (!hero.HasMet && settings.PreventTalkingToHeroesHaveNotMetBefore)
                return new TextObject("{=TPV2_UnmetRule}You need to meet this hero first.");

            if (settings.RequireMinimumRelationship && (!pigeon || settings.ApplyRelationshipRuleToPigeon))
            {
                int minimum = Math.Max(-100, Math.Min(100, settings.MinimumRelationshipToTalk));

                if (player.GetRelation(hero) < minimum)
                    return new TextObject("{=TPV2_RelationRule}This hero requires a relationship of at least {MINIMUM}.").SetTextVariable("MINIMUM", minimum);
            }
            return null;
        }

        private static int Quote(double distance, int minimum, float multiplier, float perUnit)
        {
            minimum = Math.Max(0, Math.Min(100000, minimum));

            if (float.IsNaN(multiplier) || float.IsNaN(perUnit))
                return minimum;

            double scaled = distance * Math.Max(0, Math.Min(100, multiplier)) * Math.Max(0, Math.Min(100000, perUnit));

            return (int)Math.Max(minimum, Math.Min(int.MaxValue, scaled));
        }

        internal static TextObject NotEnoughGold(int cost) => new TextObject("{=TPV2_NotEnoughGold}Not enough gold! You need {COST} gold.").SetTextVariable("COST", cost);
    }

    internal readonly struct RequestStatus
    {
        internal readonly bool Visible;
        internal readonly bool Enabled;
        internal readonly bool Queued;
        internal readonly int Cost;
        internal readonly TextObject Message;

        internal RequestStatus(TextObject message, int cost = 0, bool enabled = false, bool queued = false)
        {
            Visible = true;
            Enabled = enabled;
            Queued = queued;
            Cost = cost;
            Message = message;
        }
    }
}
