using System;
using Bannerlord.UIExtenderEx;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TelepathyV2.Patches;

namespace TelepathyV2
{
    public sealed class TelepathySubModule : MBSubModuleBase
    {
        private const string HarmonyId = "TelepathyV2.Harmony";
        private Harmony _harmony;
        private UIExtender _extender;
        private TelepathyBehaviour _behaviour;
        private bool _enabled;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            if (_enabled)
                return;

            try
            {
                // Check that failed conversations can be cleaned up before exposing the button.
                MapConversationSession.VerifyConversationApi();
                _harmony = new Harmony(HarmonyId);
                _harmony.CreateClassProcessor(typeof(RemoteDialoguePatch)).Patch();

                _extender = UIExtender.Create("TelepathyV2");
                _extender.Register(typeof(TelepathySubModule).Assembly);
                _extender.Enable();
                _enabled = true;
            }
            catch (Exception exception)
            {
                Debug.PrintError($"[TelepathyV2] Failed to initialize the dialogue patch or Encyclopedia UI: {exception}");
                Unregister();
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            Unregister();
            base.OnSubModuleUnloaded();
        }

        private void Unregister()
        {
            _enabled = false;
            _harmony?.UnpatchAll(HarmonyId);
            _harmony = null;
            _extender?.Deregister();
            _extender = null;
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);

            if (_enabled && game.GameType is Campaign campaign && gameStarterObject is CampaignGameStarter starter)
            {
                _behaviour = new TelepathyBehaviour(campaign);
                starter.AddBehavior(_behaviour);
            }
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            _behaviour?.Tick(dt);
        }

        public override void OnGameEnd(Game game)
        {
            _behaviour?.EndSession();
            _behaviour = null;
            base.OnGameEnd(game);
        }
    }
}
