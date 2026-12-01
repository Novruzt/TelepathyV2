using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Conversation;

namespace TelepathyV2.Patches
{
    [HarmonyPatch(typeof(ConversationSentence), "RunCondition", new System.Type[0])]
    internal static class RemoteDialoguePatch
    {
        // Vanilla IDs for actions that need an in-person meeting.
        private static readonly HashSet<string> PhysicalOptions = new HashSet<string>
        {
            "main_option_hostile_1", "main_option_hostile_1_2",
            "main_option_discussions_1", "main_option_discussions_2",
            "main_option_prisoner_interaction", "player_prisoner_talk_let_go", "player_prisoner_talk",
            "main_option_faction_hire", "companion_rejoin_after_emprisonment_role", "caravan_create_conversation_1",
            "clan_member_manage_troops", "clan_member_manage_inventory",
            "player_is_leaving_neutral_or_friendly", "player_is_leaving_enemy_polite", "player_is_leaving_enemy_prisoner"
        };

        private static readonly HashSet<string> QuestOptions = new HashSet<string>
        {
            "hero_give_issue", "hero_task_given", "hero_task_given_alternative"
        };

        private static bool Prefix(ConversationSentence __instance, ref bool __result)
        {
            if (!TelepathyBehaviour.MeetingInProgress)
                return true;

            // The start token is shared with other mods. Leave unlisted lines to the game.
            if (!PhysicalOptions.Contains(__instance.Id) && !(QuestOptions.Contains(__instance.Id) && TelepathySettings.Current.HideQuestDialogLines))
                return true;

            __result = false;
            return false;
        }
    }
}
