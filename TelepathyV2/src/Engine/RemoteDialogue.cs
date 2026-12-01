using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    internal static class RemoteDialogue
    {
        internal static void Register(CampaignGameStarter starter, Func<Hero> getHero)
        {
            bool HasMeeting() => getHero() != null;

            // Use priority for our greeting. The engine can use registration order when priorities tie.
            starter.AddDialogLine("tpv2_start", "start", "hero_main_options",
                "{=TPV2_RemoteGreeting}What would you like to discuss?", HasMeeting, null, int.MaxValue);
            starter.AddPlayerLine("tpv2_ask", "hero_main_options", "tpv2_answer",
                "{=TPV2_Ask}I want to ask you something...", HasMeeting, null, 100);
            starter.AddDialogLine("tpv2_answer", "tpv2_answer", "tpv2_ask_2",
                "{=TPV2_WhatIsIt}What is it?", null, null, 100);
            starter.AddPlayerLine("tpv2_ask_where", "tpv2_ask_2", "tpv2_tell_where",
                "{=TPV2_Where}Where are you?", HasMeeting, null, 100);
            starter.AddDialogLine("tpv2_tell_where", "tpv2_tell_where", "hero_main_options",
                "{TPV2_LORD_LOCATION_ANSWER}", () =>
                {
                    MBTextManager.SetTextVariable("TPV2_LORD_LOCATION_ANSWER", BuildLocationAnswer(getHero()), false);
                    return true;
                }, null, 100);
            starter.AddPlayerLine("tpv2_ask_doing", "tpv2_ask_2", "tpv2_tell_doing",
                "{=TPV2_Doing}What are you doing?", HasMeeting, null, 100);
            starter.AddDialogLine("tpv2_tell_doing", "tpv2_tell_doing", "hero_main_options",
                "{TPV2_LORD_OBJECTIVE_ANSWER}", () =>
                {
                    MBTextManager.SetTextVariable("TPV2_LORD_OBJECTIVE_ANSWER", BuildObjectiveAnswer(getHero()), false);
                    return true;
                }, null, 100);
            starter.AddPlayerLine("tpv2_leave", "hero_main_options", "close_window",
                "{=TPV2_EndConversation}I must go. Farewell.", HasMeeting, null, 0);
        }

        private static TextObject BuildLocationAnswer(Hero hero)
        {
            if (ShouldRefuseAnswer(hero))
                return new TextObject("{=TPV2_NotYourBusiness}It's not your business!");

            var settlement = HeroHelper.GetClosestSettlement(hero);
            if (settlement == null)
                return new TextObject("{=TPV2_Lost}I'm lost.");

            return new TextObject(hero.CurrentSettlement != null
                ? "{=TPV2_In}I'm in {Settlement}."
                : "{=TPV2_Near}I'm near {Settlement}.")
                .SetTextVariable("Settlement", settlement.EncyclopediaLinkWithName);
        }

        private static TextObject BuildObjectiveAnswer(Hero hero)
        {
            if (ShouldRefuseAnswer(hero))
                return new TextObject("{=TPV2_NotYourBusiness}It's not your business!");

            if (hero.CurrentSettlement != null || hero.PartyBelongedTo == null)
                return new TextObject("{=TPV2_Nothing}Nothing actually.");

            return new TextObject("{=TPV2_Moving}I'm on the move.");
        }

        private static bool ShouldRefuseAnswer(Hero hero)
        {
            Hero player = HeroHelper.PlayerHero;

            if (player.IsEnemy(hero) && hero.Clan?.Kingdom?.RulingClan?.Leader != player)
                return true;

            return hero.MapFaction != null && player.MapFaction != null &&
                FactionManager.IsAtWarAgainstFaction(hero.MapFaction, player.MapFaction) && !player.IsFriend(hero);
        }
    }
}
