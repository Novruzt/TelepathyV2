using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    internal static class CallNotifications
    {
        internal static void Queued(Hero hero)
        {
            Show(new TextObject("{=TPV2_Queued}Remote conversation with {HERO} queued.").SetTextVariable("HERO", hero.Name));
        }

        internal static void Withdrawn(Hero hero)
        {
            Show(new TextObject("{=TPV2_Cancelled}Remote conversation with {HERO} cancelled.").SetTextVariable("HERO", hero.Name));
        }

        internal static void Cancelled(Hero hero, TextObject reason)
        {
            var message = new TextObject("{=TPV2_RequestFailed}Remote conversation with {HERO} cancelled. {REASON}");
            message.SetTextVariable("HERO", hero?.Name ?? new TextObject("{=TPV2_UnknownHero}an unavailable hero"));
            message.SetTextVariable("REASON", reason);
            Show(message);
        }

        internal static void Show(TextObject message)
        {
            if (message != null)
                InformationManager.DisplayMessage(new InformationMessage(message.ToString()));
        }
    }
}
