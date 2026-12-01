using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    internal sealed class PendingCallQueue
    {
        private readonly List<PendingCall> _calls = new List<PendingCall>();

        internal int Count => _calls.Count;

        internal PendingCall Find(Hero hero)
        {
            return hero == null ? null : _calls.Find(call => call.HeroId == hero.StringId);
        }

        internal void Add(PendingCall call) => _calls.Add(call);

        internal void Remove(PendingCall call) => _calls.Remove(call);

        internal void Clear() => _calls.Clear();

        internal void SyncData(IDataStore dataStore) => PendingCallSave.SyncData(dataStore, _calls);

        internal IEnumerable<PendingCall> ReadyAt(double now)
        {
            foreach (PendingCall call in _calls)
            {
                if (call.IsReady(now))
                    yield return call;
            }
        }

        internal void Advance(double now, Vec2? playerPosition, TelepathySettings settings, Action<Hero, TextObject> onCancelled)
        {
            for (int index = 0; index < _calls.Count;)
            {
                PendingCall call = _calls[index];
                Hero hero = Hero.Find(call.HeroId);
                TextObject reason = CallRequestRules.GetRestriction(hero, settings, call.IsPigeon);

                if (reason == null && call.HasExpired(now))
                    reason = new TextObject("{=TPV2_PigeonLost}The pigeon could not complete its journey.");

                if (reason != null)
                {
                    _calls.RemoveAt(index);
                    onCancelled(hero, reason);
                    continue;
                }

                if (call.IsPigeon && !call.HasArrived)
                    call.Advance(now, HeroHelper.TryGetHeroPosition(hero), playerPosition);

                index++;
            }
        }
    }
}
