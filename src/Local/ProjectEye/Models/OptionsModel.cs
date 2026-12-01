using ProjectEye.Core.Models.Options;
using ProjectEye.Core.Service;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ProjectEye.Models
{
    public class OptionsModel : UINotifyPropertyChanged
    {
        private ProjectEye.Core.Models.Options.OptionsModel data_;
        public ProjectEye.Core.Models.Options.OptionsModel Data
        {
            get
            {
                return data_;
            }
            set
            {
                data_ = value;
                OnPropertyChanged("Data");
            }
        }

        private string version_;
        public string Version
        {
            get
            {
                return version_;
            }
            set
            {
                version_ = value;
                OnPropertyChanged("Version");
            }
        }

        public string VersionLink
        {
            get
            {
                return "https://github.com/TextbookStyle/ProjectEye-Continued/tree/" + Version;
            }

        }
        public string SelectedItem { get; set; }
        public List<ThemeModel> Themes { get; set; }
        public List<ComboxModel> PreAlertActions { get; set; }
        public List<AnimationModel> Animations { get; set; }
        public List<ComboxModel> Languages { get; set; }

        public ThemeModel SelectedTheme
        {
            get { return Themes.FirstOrDefault(item => item.ThemeName == Data.Style.Theme.ThemeName); }
            set
            {
                if (value == null) return;
                Data.Style.Theme = value;
                OnPropertyChanged(nameof(SelectedThemeName));
            }
        }

        public string SelectedThemeName
        {
            get { return Data.Style.Theme.ThemeName; }
            set { SelectedTheme = Themes.FirstOrDefault(item => item.ThemeName == value); }
        }

        public ComboxModel SelectedLanguage
        {
            get
            {
                return Languages.Find(item => item.Value == Data.Style.Language?.Value) ??
                    Languages.Find(item => item.Value == SystemResourcesService.DefaultLanguageId);
            }
            set { if (value != null) Data.Style.Language = value; }
        }

        public string PreAlertSubtitle
        {
            get { return SystemResourcesService.LocalizeDefaultText(Data.Style.PreAlertSubtitle,
                StyleModel.DefaultPreAlertSubtitle, "Lang_DefaultPreAlertSubtitle"); }
            set { if (value != PreAlertSubtitle) Data.Style.PreAlertSubtitle = value; }
        }

        public string PreAlertMessage
        {
            get { return SystemResourcesService.LocalizeDefaultText(Data.Style.PreAlertMessage,
                StyleModel.DefaultPreAlertMessage, "Lang_DefaultPreAlertMessage"); }
            set { if (value != PreAlertMessage) Data.Style.PreAlertMessage = value; }
        }

        public AnimationModel SelectedAnimation
        {
            get { return Animations.FirstOrDefault(item => item.ID == Data.Style.TipWindowAnimation.ID); }
            set { if (value != null) Data.Style.TipWindowAnimation = value; }
        }

        public ComboxModel SelectedPreAlertAction
        {
            get { return PreAlertActions.FirstOrDefault(item => item.Value == Data.Style.PreAlertAction.Value); }
            set { if (value != null) Data.Style.PreAlertAction = value; }
        }

        internal void RefreshChoices(SystemResourcesService resources)
        {
            Themes = resources.Themes;
            Languages = resources.Languages;
            Animations = resources.Animations;
            PreAlertActions = resources.PreAlertActions;
            OnPropertyChanged(nameof(Themes));
            OnPropertyChanged(nameof(Languages));
            OnPropertyChanged(nameof(Animations));
            OnPropertyChanged(nameof(PreAlertActions));
            OnPropertyChanged(nameof(SelectedTheme));
            OnPropertyChanged(nameof(SelectedThemeName));
            OnPropertyChanged(nameof(SelectedLanguage));
            OnPropertyChanged(nameof(SelectedAnimation));
            OnPropertyChanged(nameof(SelectedPreAlertAction));
            OnPropertyChanged(nameof(PreAlertSubtitle));
            OnPropertyChanged(nameof(PreAlertMessage));
        }

        public bool IsPreAlert
        {
            get
            {
                return Data.Style.IsPreAlert;
            }
            set
            {
                Data.Style.IsPreAlert = value;
                OnPropertyChanged(nameof(IsPreAlert));
                OnPropertyChanged(nameof(PreAlertConfigVisibility));
            }
        }
        public Visibility PreAlertConfigVisibility
        {
            get
            {
                return Data.Style.IsPreAlert ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public bool IsBreakProgressList
        {
            get
            {
                return Data.Behavior.IsBreakProgressList;
            }
            set
            {
                Data.Behavior.IsBreakProgressList = value;
                OnPropertyChanged(nameof(IsBreakProgressList));
                OnPropertyChanged(nameof(BreakProgressListVisibility));
            }
        }
        public Visibility BreakProgressListVisibility
        {
            get
            {

                return Data.Behavior.IsBreakProgressList ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        //是否显示模态弹窗
        private bool ShowModal_ = false;
        public bool ShowModal
        {
            get
            {
                return ShowModal_;
            }
            set
            {
                ShowModal_ = value;
                OnPropertyChanged();
            }
        }
        //模态弹窗文本
        private string ModalText_ = "设置已更新";
        public string ModalText
        {
            get
            {
                return ModalText_;
            }
            set
            {
                ModalText_ = value;
                OnPropertyChanged();
            }
        }

        public Visibility AutoDarkConfigVisibility
        {
            get
            {
                return IsAutoDark ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public bool IsAutoDark
        {
            get
            {
                return Data.Style.IsAutoDarkMode;
            }
            set
            {
                Data.Style.IsAutoDarkMode = value;
                OnPropertyChanged(nameof(IsAutoDark));
                OnPropertyChanged(nameof(AutoDarkConfigVisibility));
            }
        }

        ///// <summary>
        ///// 预提醒选项是否可用
        ///// </summary>
        //public bool IsPreTipEnabled
        //{
        //    get
        //    {
        //        return Data.Style.IsTipAsk;
        //    }
        //}
        /// <summary>
        /// 鼠标穿透是否可用
        /// </summary>
        public bool IsThruTipWindowEnabled => !Data.Style.IsTipAsk && !UseCompactReminder;

        public bool UseCompactReminder
        {
            get => Data.Behavior.UseCompactReminder;
            set
            {
                Data.Behavior.UseCompactReminder = value;
                OnPropertyChanged(nameof(UseCompactReminder));
                OnPropertyChanged(nameof(IsThruTipWindowEnabled));
            }
        }
        public bool IsTipAsk
        {
            get
            {
                return Data.Style.IsTipAsk;
            }
            set
            {
                Data.Style.IsTipAsk = value;
                //if (!value && Data.Style.IsPreAlert)
                //{
                //    Data.Style.IsPreAlert = value;
                //}
                if (value && Data.Style.IsThruTipWindow)
                {
                    IsThruTipWindow = false;
                }
                OnPropertyChanged(nameof(IsTipAsk));
                OnPropertyChanged(nameof(IsThruTipWindowEnabled));

            }
        }

        public bool IsThruTipWindow
        {
            get { return Data.Style.IsThruTipWindow; }
            set
            {
                Data.Style.IsThruTipWindow = value;
                OnPropertyChanged(nameof(IsThruTipWindow));
            }
        }
    }
}
