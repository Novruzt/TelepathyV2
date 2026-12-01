using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    public sealed class TelepathyBehaviour : CampaignBehaviorBase
    {
        private readonly Campaign _campaign;
        private readonly PendingCallQueue _queue = new PendingCallQueue();
        private readonly MapConversationSession _conversation;
        private bool _sessionReady;

        public TelepathyBehaviour() : this(Campaign.Current) { }

        internal TelepathyBehaviour(Campaign campaign)
        {
            _campaign = campaign;
            _conversation = new MapConversationSession(campaign);
        }

        internal static TelepathyBehaviour Current => Campaign.Current?.GetCampaignBehavior<TelepathyBehaviour>();
        public static bool MeetingInProgress => Current?._conversation.OwnsActiveConversation == true;

        internal event Action RequestsChanged;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, _conversation.OnConversationEnded);
        }

        public override void SyncData(IDataStore dataStore)
        {
            _queue.SyncData(dataStore);

            // The new session owns its map and dialogue. Only the pending requests carry over.
            if (dataStore.IsLoading)
                _conversation.Reset();
        }

        internal void EndSession()
        {
            _sessionReady = false;
            _conversation.Reset();
            _queue.Clear();
            RequestsChanged = null;
        }

        public static void CallToTalk(Hero hero)
        {
            Current?.RequestConversation(hero, null);
        }

        public static bool IsAlreadyQueued(Hero hero)
        {
            return Current?._queue.Find(hero) != null;
        }

        public static bool CanRequestConversation(Hero hero)
        {
            RequestStatus status = Current?.DescribeRequest(hero) ?? default;
            return status.Enabled && !status.Queued;
        }

        internal RequestStatus DescribeRequest(Hero hero)
        {
            if (!_sessionReady || hero == null)
                return default;

            Hero player = HeroHelper.PlayerHero;
            if (player == null || hero == player)
                return default;

            PendingCall queued = _queue.Find(hero);

            return queued != null
                ? CallRequestRules.DescribeQueued(queued, CampaignTime.Now.ToHours)
                : CallRequestRules.Evaluate(hero, _conversation.ActiveHero, TelepathySettings.Current, out _, out _);
        }

        internal void RequestConversation(Hero hero, int? displayedCost)
        {
            if (!_sessionReady || _queue.Find(hero) != null)
                return;

            TelepathySettings settings = TelepathySettings.Current;
            RequestStatus offer = CallRequestRules.Evaluate(hero, _conversation.ActiveHero, settings, out Vec2 playerPosition, out Vec2 heroPosition);

            if (!offer.Enabled)
            {
                CallNotifications.Show(offer.Message);
                return;
            }

            // Parties or settings can change between drawing the page and clicking the button.
            if (displayedCost.HasValue && displayedCost.Value != offer.Cost)
            {
                CallNotifications.Show(new TextObject("{=TPV2_PriceChanged}The pigeon price changed. Review the new price before sending."));
                RequestsChanged?.Invoke();

                return;
            }

            PendingCall call = CallRequestRules.CreateCall(hero, CampaignTime.Now.ToHours, settings, offer.Cost, playerPosition, heroPosition);
            _queue.Add(call);

            CallNotifications.Queued(hero);
            RequestsChanged?.Invoke();
        }

        internal void CancelRequest(Hero hero)
        {
            PendingCall call = _queue.Find(hero);

            if (call != null)
            {
                _queue.Remove(call);
                CallNotifications.Withdrawn(hero);
            }

            RequestsChanged?.Invoke();
        }

        // Flight follows campaign time. Opening a conversation waits for a free map in Tick.
        private void OnHourlyTick()
        {
            if (!_sessionReady || _queue.Count == 0)
                return;

            double now = CampaignTime.Now.ToHours;
            Vec2? playerPosition = HeroHelper.TryGetHeroPosition(HeroHelper.PlayerHero);
            _queue.Advance(now, playerPosition, TelepathySettings.Current, CallNotifications.Cancelled);

            RequestsChanged?.Invoke();
        }

        internal void Tick(float dt)
        {
            if (!_sessionReady || Campaign.Current != _campaign)
                return;

            MapConversationSession.DeliveryState state = _conversation.Update(dt);

            if (state == MapConversationSession.DeliveryState.Closed)
                RequestsChanged?.Invoke();

            if (state != MapConversationSession.DeliveryState.Free)
                return;

            if (_queue.Count == 0)
            {
                _conversation.ReleaseMapPause();
                return;
            }

            MapState map = null;

            foreach (PendingCall call in _queue.ReadyAt(CampaignTime.Now.ToHours))
            {
                if (map == null && !_conversation.TryGetFreeMap(out map))
                {
                    _conversation.ReleaseMapPause();
                    return;
                }

                Hero hero = Hero.Find(call.HeroId);
                TextObject restriction = CallRequestRules.GetRestriction(hero, TelepathySettings.Current, call.IsPigeon);

                if (restriction == null && HeroHelper.IsBusy(hero))
                    continue;

                if (restriction == null && HeroHelper.PlayerHero.Gold < call.Cost)
                    restriction = CallRequestRules.NotEnoughGold(call.Cost);

                CampaignTimeControlMode mode = _campaign.TimeControlMode;

                if (restriction == null && mode != CampaignTimeControlMode.Stop && mode != CampaignTimeControlMode.FastForwardStop)
                {
                    _conversation.PauseMapForStartup(map, mode);
                    return;
                }

                _queue.Remove(call);

                if (restriction == null)
                    _conversation.Open(hero, call.Cost, map);
                else
                    CallNotifications.Cancelled(hero, restriction);

                RequestsChanged?.Invoke();

                return;
            }

            _conversation.ReleaseMapPause();
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            if (_sessionReady)
                return;

            RemoteDialogue.Register(starter, () => _conversation.ActiveHero);
            _sessionReady = true;
        }
    }
}
