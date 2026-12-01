using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SandBox.View.Map;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ScreenSystem;

namespace TelepathyV2
{
    internal sealed class MapConversationSession
    {
        internal enum DeliveryState { Free, Waiting, Closed }

        private const float MapHandoffSeconds = 0.5f;
        private static readonly TextObject FailedConversation = new TextObject("{=TPV2_StartupFailed}The remote conversation could not start.");
        private static Action<ConversationManager, bool> _setMapActivationPending;
        private readonly Campaign _campaign;
        private Meeting _meeting;
        private MapState _pausedMap;
        private CampaignTimeControlMode _resumeMode;
        private float _mapHandoffRemaining;

        internal MapConversationSession(Campaign campaign)
        {
            _campaign = campaign;
        }

        internal Hero ActiveHero => _meeting?.Hero;
        internal bool OwnsActiveConversation => _meeting != null && !_meeting.Ended && Hero.OneToOneConversationHero == _meeting.Hero;

        internal static void VerifyConversationApi()
        {
            // Needed only when opening the native conversation fails halfway through.
            var setter = AccessTools.PropertySetter(typeof(ConversationManager), nameof(ConversationManager.NeedsToActivateForMapConversation));

            if (setter == null)
                throw new MissingMethodException(typeof(ConversationManager).FullName, "set_NeedsToActivateForMapConversation");

            _setMapActivationPending = (Action<ConversationManager, bool>)Delegate.CreateDelegate(typeof(Action<ConversationManager, bool>), setter);
        }

        internal void Reset()
        {
            _meeting = null;
            _pausedMap = null;
            _mapHandoffRemaining = 0;
        }

        internal DeliveryState Update(float dt)
        {
            if (_meeting != null)
            {
                if (_meeting.Map.MapConversationActive)
                    return DeliveryState.Waiting;

                // The tableau still has agent visuals to clean up after the map view closes.
                _meeting = null;
                _mapHandoffRemaining = MapHandoffSeconds;

                return DeliveryState.Closed;
            }

            if (_mapHandoffRemaining > 0)
            {
                _mapHandoffRemaining -= dt;

                if (_mapHandoffRemaining <= 0)
                    ReleaseMapPause();

                return DeliveryState.Waiting;
            }

            return DeliveryState.Free;
        }

        internal void PauseMapForStartup(MapState map, CampaignTimeControlMode mode)
        {
            if (_campaign.TimeControlModeLock ||
                (mode != CampaignTimeControlMode.StoppablePlay && mode != CampaignTimeControlMode.StoppableFastForward))
                return;

            // Give the moving map a paused frame before the native scene opens.
            _resumeMode = mode;
            _pausedMap = map;
            _campaign.TimeControlMode = CampaignTimeControlMode.Stop;
        }

        internal void ReleaseMapPause()
        {
            MapState pausedMap = _pausedMap;
            _pausedMap = null;
            // Resume only the pause we started, and only if the same map is still free.
            if (pausedMap != null && _campaign.TimeControlMode == CampaignTimeControlMode.Stop &&
                TryGetFreeMap(out MapState map) && map == pausedMap)
                _campaign.TimeControlMode = _resumeMode;
        }

        internal bool TryGetFreeMap(out MapState map)
        {
            GameStateManager states = Game.Current?.GameStateManager;
            map = states?.ActiveState as MapState;

            // After farewell, the activation hint stayed set and blocked the next queued call.
            // Use the live map and conversation state to decide when the map is free.
            if (!(map?.Handler is MapScreen screen) || ScreenManager.TopScreen != screen || !screen.IsReady ||
                screen.IsEscapeMenuOpened || states.ActiveStateDisabledByUser || map.AtMenu || map.MapConversationActive ||
                screen.GetMapView<MapEncyclopediaView>()?.IsEncyclopediaOpen == true || CampaignMission.Current != null ||
                _campaign.ConversationManager.IsConversationInProgress ||
                _campaign.ConversationManager.IsConversationFlowActive ||
                _campaign.SaveHandler.IsSaving || _campaign.CurrentConversationContext != ConversationContext.Default)
                return false;

            Hero player = HeroHelper.PlayerHero;

            return player != null && !player.IsDead && !player.IsPrisoner && MobileParty.MainParty?.IsActive == true &&
                PartyBase.MainParty != null && PlayerEncounter.Current == null && PlayerEncounter.LocationEncounter == null &&
                !HeroHelper.IsBusy(player);
        }

        internal void Open(Hero hero, int cost, MapState map)
        {
            var meeting = new Meeting(hero, map);
            var manager = _campaign.ConversationManager;
            Hero payer = HeroHelper.PlayerHero;
            bool charged = false;
            _meeting = meeting;
            try
            {
                var player = new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty,
                    noHorse: true, noBodyguards: true);
                // A settled hero can have no party. The native map view accepts that.
                var partner = new ConversationCharacterData(hero.CharacterObject, hero.PartyBelongedTo?.Party,
                    noHorse: true, noBodyguards: true);

                if (cost > 0)
                {
                    // The conversation UI reads the balance as it opens.
                    payer.ChangeHeroGold(-cost);
                    charged = true;
                }

                CampaignMapConversation.OpenConversation(player, partner);
                if (map.MapConversationActive && manager.IsConversationFlowActive && manager.OneToOneConversationHero == hero)
                    return;

                Debug.PrintError($"[TelepathyV2] Map conversation did not activate for {hero.StringId}.");
            }
            catch (Exception exception)
            {
                Debug.PrintError($"[TelepathyV2] OpenConversation failed for {hero.StringId}: {exception}");
            }

            if (charged)
                payer.ChangeHeroGold(cost);

            AbortMeeting(meeting);
            _mapHandoffRemaining = MapHandoffSeconds;
        }

        private void AbortMeeting(Meeting meeting)
        {
            var manager = _campaign.ConversationManager;

            if (manager.IsConversationFlowActive && manager.OneToOneConversationHero != meeting.Hero)
            {
                _meeting = null;
                CallNotifications.Cancelled(meeting.Hero, FailedConversation);
                return;
            }

            try
            {
                // Clear the deferred activation before tearing down the partial scene.
                _setMapActivationPending(manager, false);

                if (meeting.Map.MapConversationActive || manager.IsConversationFlowActive)
                    manager.EndConversation();
            }
            catch (Exception exception)
            {
                Debug.PrintError($"[TelepathyV2] Error ending a failed remote conversation: {exception}");
            }
            finally
            {
                try
                {
                    if (meeting.Map.MapConversationActive)
                        meeting.Map.OnMapConversationOver();
                }
                catch (Exception exception)
                {
                    Debug.PrintError($"[TelepathyV2] Error releasing the failed map conversation view: {exception}");
                }
                finally
                {
                    _meeting = null;
                }
            }

            CallNotifications.Cancelled(meeting.Hero, FailedConversation);
        }

        internal void OnConversationEnded(IEnumerable<CharacterObject> participants)
        {
            if (_meeting != null && participants.Contains(_meeting.Hero.CharacterObject))
                _meeting.Ended = true;
        }

        private sealed class Meeting
        {
            internal readonly Hero Hero;
            internal readonly MapState Map;
            internal bool Ended;

            internal Meeting(Hero hero, MapState map)
            {
                Hero = hero;
                Map = map;
            }
        }
    }
}
