using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.Encyclopedia.Pages;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TelepathyV2
{
    [ViewModelMixin("RefreshValues")]
    public sealed class EncyclopediaHeroPageVMMixin : BaseViewModelMixin<EncyclopediaHeroPageVM>
    {
        private TelepathyBehaviour _behaviour;
        private TelepathyBehaviour.RequestStatus _offer;

        public EncyclopediaHeroPageVMMixin(EncyclopediaHeroPageVM vm) : base(vm)
        {
            OnRefresh();
        }

        public override void OnRefresh()
        {
            TelepathyBehaviour current = TelepathyBehaviour.Current;
            // The page can outlive a campaign load. Listen to the current queue only.
            if (_behaviour != current)
            {
                if (_behaviour != null)
                    _behaviour.RequestsChanged -= OnRefresh;

                _behaviour = current;

                if (_behaviour != null)
                    _behaviour.RequestsChanged += OnRefresh;
            }

            _offer = _behaviour?.DescribeRequest(ViewModel?.Obj as Hero) ?? default;

            OnPropertyChanged(nameof(TelepathyVisible));
            OnPropertyChanged(nameof(TelepathyEnabled));
            OnPropertyChanged(nameof(TelepathyButtonText));
            OnPropertyChanged(nameof(TelepathyStatus));
            OnPropertyChanged(nameof(TelepathyStatusVisible));
            OnPropertyChanged(nameof(TelepathyCost));
            OnPropertyChanged(nameof(TelepathyCostVisible));
        }

        public override void OnFinalize()
        {
            if (_behaviour != null)
                _behaviour.RequestsChanged -= OnRefresh;

            _behaviour = null;

            base.OnFinalize();
        }

        [DataSourceMethod]
        public void ExecuteTelepathyRequest()
        {
            var hero = ViewModel?.Obj as Hero;

            if (_offer.Queued)
                _behaviour?.CancelRequest(hero);
            else
                _behaviour?.RequestConversation(hero, _offer.Cost);

            OnRefresh();
        }

        [DataSourceProperty]
        public bool TelepathyVisible => _offer.Visible;

        [DataSourceProperty]
        public bool TelepathyEnabled => _offer.Enabled;

        [DataSourceProperty]
        public string TelepathyButtonText => new TextObject(_offer.Queued ? "{=TPV2_CancelRequest}Cancel request" : "{=TelepathyV2_Talk_To_Me}Talk to me!").ToString();

        [DataSourceProperty]
        public string TelepathyStatus => _offer.Message?.ToString() ?? string.Empty;

        [DataSourceProperty]
        public bool TelepathyStatusVisible => _offer.Message != null;

        [DataSourceProperty]
        public int TelepathyCost => _offer.Cost;

        [DataSourceProperty]
        public bool TelepathyCostVisible => TelepathyCost > 0;
    }
}
