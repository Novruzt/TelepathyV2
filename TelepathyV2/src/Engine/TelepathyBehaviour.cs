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
    public sealed class TelepathyBehaviour : CampaignBehaviorBase
    {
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

        private const string QueueSaveKey = "TelepathyV2.PendingCalls.v1";
        private const float MapHandoffSeconds = 0.5f;
        private static readonly TextObject FailedConversation = new TextObject("{=TPV2_StartupFailed}The remote conversation could not start.");
        private readonly Campaign _campaign;
        private readonly List<PendingCall> _queue = new List<PendingCall>();
        private Meeting _meeting;
        private MapState _pausedMap;
        private CampaignTimeControlMode _resumeMode;
        private float _mapHandoffRemaining;
        private bool _sessionReady;

        public TelepathyBehaviour() : this(Campaign.Current) { }

        internal TelepathyBehaviour(Campaign campaign)
        {
            _campaign = campaign;
        }

        internal static TelepathyBehaviour Current => Campaign.Current?.GetCampaignBehavior<TelepathyBehaviour>();
        public static bool MeetingInProgress => Current?._meeting is Meeting meeting && !meeting.Ended && Hero.OneToOneConversationHero == meeting.Hero;
        internal static Action<ConversationManager, bool> SetMapActivationPending { get; private set; }
        private static Hero PlayerHero => (Game.Current?.PlayerTroop as CharacterObject)?.HeroObject;

        internal event Action RequestsChanged;

        internal static void VerifyConversationApi()
        {
            // Needed only when opening the native conversation fails halfway through.
            var setter = AccessTools.PropertySetter(typeof(ConversationManager), nameof(ConversationManager.NeedsToActivateForMapConversation));

            if (setter == null)
                throw new MissingMethodException(typeof(ConversationManager).FullName, "set_NeedsToActivateForMapConversation");

            SetMapActivationPending = (Action<ConversationManager, bool>)Delegate.CreateDelegate(typeof(Action<ConversationManager, bool>), setter);
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, OnConversationEnded);
        }

        public override void SyncData(IDataStore dataStore)
        {
            // The old static queue was lost on reload. Save the requests as plain text
            // so a pending call never makes the save depend on TelepathyV2 types.
            string saved = dataStore.IsSaving && _queue.Count > 0 ? string.Join("\n", _queue.Select(call => call.Save())) : null;

            dataStore.SyncData(QueueSaveKey, ref saved);

            if (!dataStore.IsLoading)
                return;

            // The new session owns its map and dialogue. Only the pending requests carry over.
            _queue.Clear();
            _meeting = null;
            _pausedMap = null;
            _mapHandoffRemaining = 0;

            if (string.IsNullOrEmpty(saved))
                return;

            var heroIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (string record in saved.Split('\n'))
            {
                PendingCall call = PendingCall.Load(record);

                if (call != null && heroIds.Add(call.HeroId))
                    _queue.Add(call);
            }
        }

        internal void EndSession()
        {
            _sessionReady = false;
            _meeting = null;
            _pausedMap = null;
            _mapHandoffRemaining = 0;
            _queue.Clear();
            RequestsChanged = null;
        }

        public static void CallToTalk(Hero hero)
        {
            Current?.RequestConversation(hero, null);
        }

        public static bool IsAlreadyQueued(Hero hero)
        {
            return Current?.FindRequest(hero) != null;
        }

        public static bool CanRequestConversation(Hero hero)
        {
            RequestStatus status = Current?.DescribeRequest(hero) ?? default;
            return status.Enabled && !status.Queued;
        }

        private PendingCall FindRequest(Hero hero)
        {
            return hero == null ? null : _queue.Find(call => call.HeroId == hero.StringId);
        }

        internal RequestStatus DescribeRequest(Hero hero)
        {
            if (!_sessionReady || hero == null)
                return default;

            Hero player = PlayerHero;
            if (player == null || hero == player)
                return default;

            PendingCall queued = FindRequest(hero);

            if (queued != null)
            {
                double now = CampaignTime.Now.ToHours;
                TextObject status = queued.IsReady(now)
                    ? new TextObject("{=TPV2_Ready}Ready. Return to the campaign map when free.")
                    : queued.HasArrived
                        ? new TextObject("{=TPV2_Delay}Waiting for the minimum delay.")
                        : new TextObject("{=TPV2_InFlight}Pigeon in flight.");

                return new RequestStatus(status, queued.Cost, enabled: true, queued: true);
            }

            return EvaluateRequest(hero, HeroHelper.Settings, out _, out _);
        }

        private RequestStatus EvaluateRequest(Hero hero, TelepathySettings settings, out Vec2 playerPosition, out Vec2 heroPosition)
        {
            playerPosition = heroPosition = Vec2.Zero;

            if (!_sessionReady || hero == null)
                return default;


            Hero player = PlayerHero;
            if (player == null || hero == player)
                return default;

            TextObject restriction = GetRestriction(hero, settings, settings.PigeonPostMode);

            if (restriction != null)
                return new RequestStatus(restriction);

            if (_meeting?.Hero == hero)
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
                    cost = PendingCall.Quote(PendingCall.Distance(playerPosition, heroPosition), settings.PigeonBaseCost, settings.PigeonDistanceMultiplier, settings.CostPerDistance);

                    if (player.Gold < cost)
                        return new RequestStatus(NotEnoughGold(cost), cost);
                }
            }

            return new RequestStatus(null, cost, enabled: true);
        }

        internal void RequestConversation(Hero hero, int? displayedCost)
        {
            if (FindRequest(hero) != null)
                return;

            TelepathySettings settings = HeroHelper.Settings;
            RequestStatus offer = EvaluateRequest(hero, settings, out Vec2 playerPosition, out Vec2 heroPosition);

            if (!offer.Enabled)
            {
                Notify(offer.Message);
                return;
            }

            // Parties or settings can change between drawing the page and clicking the button.
            if (displayedCost.HasValue && displayedCost.Value != offer.Cost)
            {
                Notify(new TextObject("{=TPV2_PriceChanged}The pigeon price changed. Review the new price before sending."));
                RequestsChanged?.Invoke();

                return;
            }

            int delay = Math.Max(0, Math.Min(168, settings.MinDelayHours));
            double now = CampaignTime.Now.ToHours;

            PendingCall call = settings.PigeonPostMode
                ? PendingCall.Pigeon(hero.StringId, now, delay, offer.Cost,
                    Math.Max(1, Math.Min(300, settings.PigeonSpeedPerHour)), playerPosition, heroPosition)
                : PendingCall.Direct(hero.StringId, now, delay);

            _queue.Add(call);

            Notify(new TextObject("{=TPV2_Queued}Remote conversation with {HERO} queued.").SetTextVariable("HERO", hero.Name));
            RequestsChanged?.Invoke();
        }

        internal void CancelRequest(Hero hero)
        {
            PendingCall call = FindRequest(hero);

            if (call != null)
            {
                _queue.Remove(call);
                Notify(new TextObject("{=TPV2_Cancelled}Remote conversation with {HERO} cancelled.").SetTextVariable("HERO", hero.Name));
            }

            RequestsChanged?.Invoke();
        }

        // Flight follows campaign time. Opening a conversation waits for a free map in Tick.
        private void OnHourlyTick()
        {
            if (!_sessionReady || _queue.Count == 0)
                return;

            double now = CampaignTime.Now.ToHours;
            Vec2? playerPosition = HeroHelper.TryGetHeroPosition(PlayerHero);
            TelepathySettings settings = HeroHelper.Settings;

            for (int index = 0; index < _queue.Count;)
            {
                PendingCall call = _queue[index];
                Hero hero = Hero.Find(call.HeroId);
                TextObject reason = GetRestriction(hero, settings, call.IsPigeon);

                if (reason == null && call.HasExpired(now))
                    reason = new TextObject("{=TPV2_PigeonLost}The pigeon could not complete its journey.");

                if (reason != null)
                {
                    _queue.RemoveAt(index);
                    NotifyCancelled(hero, reason);
                    continue;
                }

                if (call.IsPigeon && !call.HasArrived)
                    call.Advance(now, HeroHelper.TryGetHeroPosition(hero), playerPosition);

                index++;
            }

            RequestsChanged?.Invoke();
        }

        internal void Tick(float dt)
        {
            if (!_sessionReady || Campaign.Current != _campaign)
                return;

            if (_meeting != null)
            {
                if (_meeting.Map.MapConversationActive)
                    return;

                // The tableau still has agent visuals to clean up after the map view closes.
                _meeting = null;
                _mapHandoffRemaining = MapHandoffSeconds;
                RequestsChanged?.Invoke();

                return;
            }

            if (_mapHandoffRemaining > 0)
            {
                _mapHandoffRemaining -= dt;

                if (_mapHandoffRemaining <= 0)
                    ReleaseMapPause();

                return;
            }

            if (_queue.Count == 0)
            {
                ReleaseMapPause();
                return;
            }

            double now = CampaignTime.Now.ToHours;
            MapState map = null;

            for (int index = 0; index < _queue.Count; index++)
            {
                PendingCall call = _queue[index];

                if (!call.IsReady(now))
                    continue;

                if (map == null && !CanStartMeetingNow(out map))
                {
                    ReleaseMapPause();
                    return;
                }

                Hero hero = Hero.Find(call.HeroId);
                TextObject restriction = GetRestriction(hero, HeroHelper.Settings, call.IsPigeon);

                if (restriction == null && HeroHelper.IsBusy(hero))
                    continue;

                if (restriction == null && PlayerHero.Gold < call.Cost)
                    restriction = NotEnoughGold(call.Cost);

                CampaignTimeControlMode mode = _campaign.TimeControlMode;

                if (restriction == null && mode != CampaignTimeControlMode.Stop && mode != CampaignTimeControlMode.FastForwardStop)
                {
                    PauseMapForStartup(map, mode);
                    return;
                }

                _queue.RemoveAt(index);

                if (restriction == null)
                    StartMeeting(hero, call, map);
                else
                    NotifyCancelled(hero, restriction);

                RequestsChanged?.Invoke();

                return;
            }

            ReleaseMapPause();
        }

        private void PauseMapForStartup(MapState map, CampaignTimeControlMode mode)
        {
            if (_campaign.TimeControlModeLock ||
                (mode != CampaignTimeControlMode.StoppablePlay && mode != CampaignTimeControlMode.StoppableFastForward))
                return;

            // Give the moving map a paused frame before the native scene opens.
            _resumeMode = mode;
            _pausedMap = map;
            _campaign.TimeControlMode = CampaignTimeControlMode.Stop;
        }

        private void ReleaseMapPause()
        {
            MapState pausedMap = _pausedMap;
            _pausedMap = null;
            // Resume only the pause we started, and only if the same map is still free.
            if (pausedMap != null && _campaign.TimeControlMode == CampaignTimeControlMode.Stop &&
                CanStartMeetingNow(out MapState map) && map == pausedMap)
                _campaign.TimeControlMode = _resumeMode;
        }

        private bool CanStartMeetingNow(out MapState map)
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

            Hero player = PlayerHero;

            return player != null && !player.IsDead && !player.IsPrisoner && MobileParty.MainParty?.IsActive == true &&
                PartyBase.MainParty != null && PlayerEncounter.Current == null && PlayerEncounter.LocationEncounter == null &&
                !HeroHelper.IsBusy(player);
        }

        private void StartMeeting(Hero hero, PendingCall call, MapState map)
        {
            var meeting = new Meeting(hero, map);
            var manager = _campaign.ConversationManager;
            Hero payer = PlayerHero;
            bool charged = false;
            _meeting = meeting;
            try
            {
                var player = new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty,
                    noHorse: true, noBodyguards: true);
                // A settled hero can have no party. The native map view accepts that.
                var partner = new ConversationCharacterData(hero.CharacterObject, hero.PartyBelongedTo?.Party,
                    noHorse: true, noBodyguards: true);

                if (call.Cost > 0)
                {
                    // The conversation UI reads the balance as it opens.
                    payer.ChangeHeroGold(-call.Cost);
                    charged = true;
                }

                CampaignMapConversation.OpenConversation(player, partner);
                if (map.MapConversationActive && manager.IsConversationFlowActive && manager.OneToOneConversationHero == hero)
                    return;

                Debug.PrintError($"[TelepathyV2] Map conversation did not activate for {call.HeroId}.");
            }
            catch (Exception exception)
            {
                Debug.PrintError($"[TelepathyV2] OpenConversation failed for {call.HeroId}: {exception}");
            }

            if (charged)
                payer.ChangeHeroGold(call.Cost);

            AbortMeeting(meeting);
            _mapHandoffRemaining = MapHandoffSeconds;
        }

        private void AbortMeeting(Meeting meeting)
        {
            var manager = _campaign.ConversationManager;

            if (manager.IsConversationFlowActive && manager.OneToOneConversationHero != meeting.Hero)
            {
                _meeting = null;
                NotifyCancelled(meeting.Hero, FailedConversation);
                return;
            }

            try
            {
                // Clear the deferred activation before tearing down the partial scene.
                SetMapActivationPending(manager, false);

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

            NotifyCancelled(meeting.Hero, FailedConversation);
        }

        private void OnConversationEnded(IEnumerable<CharacterObject> participants)
        {
            if (_meeting != null && participants.Contains(_meeting.Hero.CharacterObject))
                _meeting.Ended = true;
        }

        private static TextObject GetRestriction(Hero hero, TelepathySettings settings, bool pigeon)
        {
            Hero player = PlayerHero;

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

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            if (_sessionReady)
                return;

            // Use priority for our greeting. The engine can use registration order when priorities tie.
            starter.AddDialogLine("tpv2_start", "start", "hero_main_options",
                "{=TPV2_RemoteGreeting}What would you like to discuss?", () => _meeting != null, null, int.MaxValue);
            starter.AddPlayerLine("tpv2_ask", "hero_main_options", "tpv2_answer",
                "{=TPV2_Ask}I want to ask you something...", () => _meeting != null, null, 100);
            starter.AddDialogLine("tpv2_answer", "tpv2_answer", "tpv2_ask_2",
                "{=TPV2_WhatIsIt}What is it?", null, null, 100);
            starter.AddPlayerLine("tpv2_ask_where", "tpv2_ask_2", "tpv2_tell_where",
                "{=TPV2_Where}Where are you?", () => _meeting != null, null, 100);
            starter.AddDialogLine("tpv2_tell_where", "tpv2_tell_where", "hero_main_options",
                "{TPV2_LORD_LOCATION_ANSWER}", () =>
                {
                    MBTextManager.SetTextVariable("TPV2_LORD_LOCATION_ANSWER", BuildLocationAnswer(), false);
                    return true;
                }, null, 100);
            starter.AddPlayerLine("tpv2_ask_doing", "tpv2_ask_2", "tpv2_tell_doing",
                "{=TPV2_Doing}What are you doing?", () => _meeting != null, null, 100);
            starter.AddDialogLine("tpv2_tell_doing", "tpv2_tell_doing", "hero_main_options",
                "{TPV2_LORD_OBJECTIVE_ANSWER}", () =>
                {
                    MBTextManager.SetTextVariable("TPV2_LORD_OBJECTIVE_ANSWER", BuildObjectiveAnswer(), false);
                    return true;
                }, null, 100);
            starter.AddPlayerLine("tpv2_leave", "hero_main_options", "close_window",
                "{=TPV2_EndConversation}I must go. Farewell.", () => _meeting != null, null, 0);
            _sessionReady = true;
        }

        private TextObject BuildLocationAnswer()
        {
            Hero hero = _meeting.Hero;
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

        private TextObject BuildObjectiveAnswer()
        {
            Hero hero = _meeting.Hero;

            if (ShouldRefuseAnswer(hero))
                return new TextObject("{=TPV2_NotYourBusiness}It's not your business!");

            if (hero.CurrentSettlement != null || hero.PartyBelongedTo == null)
                return new TextObject("{=TPV2_Nothing}Nothing actually.");

            return new TextObject("{=TPV2_Moving}I'm on the move.");
        }

        private static bool ShouldRefuseAnswer(Hero hero)
        {
            Hero player = PlayerHero;

            if (player.IsEnemy(hero) && hero.Clan?.Kingdom?.RulingClan?.Leader != player)
                return true;

            return hero.MapFaction != null && player.MapFaction != null &&
                FactionManager.IsAtWarAgainstFaction(hero.MapFaction, player.MapFaction) && !player.IsFriend(hero);
        }

        private static TextObject NotEnoughGold(int cost) => new TextObject("{=TPV2_NotEnoughGold}Not enough gold! You need {COST} gold.").SetTextVariable("COST", cost);

        private static void NotifyCancelled(Hero hero, TextObject reason)
        {
            var message = new TextObject("{=TPV2_RequestFailed}Remote conversation with {HERO} cancelled. {REASON}");
            message.SetTextVariable("HERO", hero?.Name ?? new TextObject("{=TPV2_UnknownHero}an unavailable hero"));
            message.SetTextVariable("REASON", reason);
            Notify(message);
        }

        private static void Notify(TextObject message)
        {
            if (message != null)
                InformationManager.DisplayMessage(new InformationMessage(message.ToString()));
        }
    }
}
