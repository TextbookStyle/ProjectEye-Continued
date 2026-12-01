using Project1.UI.Controls.Models;
using Project1.UI.Cores;
using Newtonsoft.Json;
using ProjectEye.Core.Models.Options;
using ProjectEye.Models.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace ProjectEye.Core.Service
{
    public class ThemeService : IService
    {
        internal const string DefaultBreakStart = "好的";
        internal const string DefaultBreakSkip = "暂时不";

        private readonly ConfigService config;
        private readonly SystemResourcesService systemResources;
        private readonly Theme theme;


        public delegate void ThemeChangedEventHandler(string OldThemeName, string NewThemeName);
        /// <summary>
        /// 当切换主题时发生
        /// </summary>
        public event ThemeChangedEventHandler OnChangedTheme;
        public ThemeService(ConfigService config,
            SystemResourcesService systemResources)
        {
            this.config = config;
            this.systemResources = systemResources;
            theme = new Theme();
        }
        public void Init()
        {
            string themeName = config.options.Style.Theme.ThemeName;
            if (systemResources.Themes.Where(m => m.ThemeName == themeName).Count() == 0)
            {
                themeName = systemResources.Themes[0].ThemeName;
                config.options.Style.Theme = systemResources.Themes[0];
                //config.Save();
            }
            Project1.UI.Cores.UIDefaultSetting.DefaultThemeName = themeName;

            Project1.UI.Cores.UIDefaultSetting.DefaultThemePath = "/ProjectEye;component/Resources/Themes/";

            HandleDarkMode();
        }
        /// <summary>
        /// 设置主题
        /// </summary>
        /// <param name="themeName"></param>
        public void SetTheme(string themeName)
        {

            if (Project1.UI.Cores.UIDefaultSetting.DefaultThemeName != themeName)
            {
                string oldName = Project1.UI.Cores.UIDefaultSetting.DefaultThemeName;

                Project1.UI.Cores.UIDefaultSetting.DefaultThemeName = themeName;

                Project1.UI.Cores.UIDefaultSetting.DefaultThemePath = "/ProjectEye;component/Resources/Themes/";

                theme.ApplyTheme();

                OnChangedTheme?.Invoke(oldName, themeName);
            }
        }

        public void HandleDarkMode()
        {
            string darkModeThemeName = "Dark";
            if (config.options.Style.IsAutoDarkMode)
            {
                var darkTheme = systemResources.Themes.Where(m => m.ThemeName == darkModeThemeName).FirstOrDefault();
                if (darkTheme == null)
                {
                    return;
                }
                DateTime startTime = new DateTime(
                    DateTime.Now.Year,
                    DateTime.Now.Month,
                    DateTime.Now.Day,
                    config.options.Style.AutoDarkStartH,
                   config.options.Style.AutoDarkStartM,
                    0);
                DateTime endTime = new DateTime(
                    DateTime.Now.Year,
                    DateTime.Now.Month,
                    DateTime.Now.Day,
                    config.options.Style.AutoDarkEndH,
                   config.options.Style.AutoDarkEndM,
                    0);

                bool isOpen = false;

                if (config.options.Style.AutoDarkStartH <= config.options.Style.AutoDarkEndH)
                {
                    isOpen = DateTime.Now >= startTime && DateTime.Now <= endTime;
                }
                else
                {
                    isOpen = DateTime.Now >= startTime || DateTime.Now <= endTime;
                }
                if (isOpen)
                {
                    if (config.options.Style.Theme != darkTheme)
                    {
                        Debug.WriteLine("dark mode open!");
                        config.options.Style.Theme = darkTheme;

                        SetTheme(darkModeThemeName);

                    }
                }
                else
                {
                    var defualtTheme = systemResources.Themes[0];
                    if (config.options.Style.Theme != defualtTheme)
                    {
                        Debug.WriteLine("dark mode close!");
                        config.options.Style.Theme = defualtTheme;

                        SetTheme(defualtTheme.ThemeName);

                    }
                }
            }
        }

        /// <summary>
        /// 读取当前屏幕的提示布局，按屏幕尺寸调整位置。
        /// </summary>
        /// <param name="themeName">主题名</param>
        /// <param name="screenName">屏幕名称</param>
        /// <returns></returns>
        public UIDesignModel LoadTipWindowUI(
            string themeName,
            string screenName)
        {
            screenName = screenName.Replace("\\", "");

            var screenSize = GetTipLayoutSize(screenName);
            var layout = ReadTipWindowUI(themeName, screenName);
            if (layout != null)
            {
                layout.FitToScreen(screenSize.Width, screenSize.Height);
                return layout;
            }
            return CreateDefaultTipWindowUI(themeName, screenSize);
        }

        internal UIDesignModel CreateDefaultTipWindowUI(string themeName, string screenName)
        {
            return CreateDefaultTipWindowUI(themeName, GetTipLayoutSize(screenName.Replace("\\", "")));
        }

        private static WindowManager.Size GetTipLayoutSize(string screenName)
        {
            var screen = System.Windows.Forms.Screen.PrimaryScreen;
            if (screenName != string.Empty)
            {
                foreach (var item in System.Windows.Forms.Screen.AllScreens)
                {
                    string itemScreenName = item.DeviceName.Replace("\\", "");
                    if (itemScreenName == screenName)
                    {
                        screen = item;
                        break;
                    }
                }
            }

            return WindowManager.GetSize(screen);
        }

        internal void SaveReminderText(string themeName, string screenName, string text)
        {
            screenName = screenName.Replace("\\", "");
            string path = GetTipLayoutPath(themeName, screenName);
            var layout = FileHelper.Exists(path)
                ? JsonConvert.DeserializeObject<UIDesignModel>(FileHelper.Read(path))
                : LoadTipWindowUI(themeName, screenName);
            if (layout?.ContainerAttr == null || layout.Elements == null)
            {
                throw new InvalidOperationException("The saved reminder layout is invalid.");
            }
            var textElement = layout.FindReminderText();
            if (textElement == null)
            {
                throw new InvalidOperationException("The layout no longer contains a reminder text element.");
            }
            textElement.Text = text;
            SaveTipWindowUI(themeName, screenName, layout);
        }

        internal void SaveTipWindowUI(string themeName, string screenName, UIDesignModel layout)
        {
            var path = GetTipLayoutPath(themeName, screenName.Replace("\\", ""));
            string destination = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonConvert.SerializeObject(layout));
                if (File.Exists(destination))
                {
                    File.Replace(temporary, destination, null);
                }
                else
                {
                    File.Move(temporary, destination);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static string GetTipLayoutPath(string themeName, string screenName)
        {
            return $"UI\\{themeName}_{screenName}.json";
        }

        private static UIDesignModel ReadTipWindowUI(string themeName, string screenName)
        {
            try
            {
                var layout = JsonConvert.DeserializeObject<UIDesignModel>(FileHelper.Read(GetTipLayoutPath(themeName, screenName)));
                if (layout?.ContainerAttr != null && layout.Elements != null)
                {
                    return layout;
                }
            }
            catch (Exception error) when (error is JsonException || error is IOException || error is UnauthorizedAccessException)
            {
                LogHelper.Warning(error.ToString());
            }

            return null;
        }

        private static UIDesignModel CreateDefaultTipWindowUI(string themeName, WindowManager.Size screenSize)
        {
            //创建默认布局
            var data = new UIDesignModel();
            data.LayoutWidth = screenSize.Width;
            data.LayoutHeight = screenSize.Height;
            data.ContainerAttr = new ContainerModel()
            {
                Background = Brushes.White,
                Opacity = .98
            };

            var elements = new List<ElementModel>();
            var tipimage = new ElementModel();
            tipimage.Type = Project1.UI.Controls.Enums.DesignItemType.Image;
            tipimage.Width = 272;
            tipimage.Opacity = 1;
            tipimage.Height = 187;
            tipimage.Image = $"pack://application:,,,/ProjectEye;component/Resources/Themes/{themeName}/Images/tipImage.png";
            tipimage.X = screenSize.Width / 2 - tipimage.Width / 2;
            tipimage.Y = screenSize.Height * .24;

            var tipText = new ElementModel();
            tipText.Type = Project1.UI.Controls.Enums.DesignItemType.Text;
            tipText.Text = StyleModel.DefaultBreakMessage;
            tipText.Opacity = 1;
            tipText.TextColor = Project1UIColor.Get("#45435b");
            tipText.Width = 500;
            tipText.Height = 66;
            tipText.X = screenSize.Width / 2 - tipText.Width / 2;
            tipText.Y = tipimage.Y + tipimage.Height + tipText.Height + 10;
            tipText.FontSize = 18;

            var restBtn = new ElementModel();
            restBtn.Type = Project1.UI.Controls.Enums.DesignItemType.Button;
            restBtn.Width = 110;
            restBtn.Height = 45;
            restBtn.FontSize = 14;
            restBtn.Text = DefaultBreakStart;
            restBtn.Opacity = 1;
            restBtn.Command = "rest";

            restBtn.X = screenSize.Width / 2 - (restBtn.Width * 2 + 10) / 2;
            restBtn.Y = tipText.Y + tipText.Height + 20;

            var breakBtn = new ElementModel();
            breakBtn.Type = Project1.UI.Controls.Enums.DesignItemType.Button;
            breakBtn.Width = 110;
            breakBtn.Height = 45;
            breakBtn.FontSize = 14;
            breakBtn.Text = DefaultBreakSkip;
            breakBtn.Style = "basic";
            breakBtn.Command = "break";
            breakBtn.Opacity = 1;
            breakBtn.X = screenSize.Width / 2 - (restBtn.Width * 2 + 10) / 2 + (restBtn.Width + 10);
            breakBtn.Y = tipText.Y + tipText.Height + 20;

            var countDownText = new ElementModel();
            countDownText.Text = "{countdown}";
            countDownText.TextAlignment = 1;
            countDownText.FontSize = 50;
            countDownText.IsTextBold = true;
            countDownText.Type = Project1.UI.Controls.Enums.DesignItemType.Text;
            countDownText.TextColor = Brushes.Black;
            countDownText.Opacity = 1;
            countDownText.Width = 100;
            countDownText.Height = 60;
            countDownText.X = screenSize.Width / 2 - countDownText.Width / 2;
            countDownText.Y = restBtn.Y + restBtn.Height;



            if (themeName == "Dark")
            {
                //深色主题的样式

                data.ContainerAttr.Background = Project1UIColor.Get("#1A1B1C");
                tipText.TextColor = Project1UIColor.Get("#D9D9D9");
                countDownText.TextColor = Project1UIColor.Get("#D9D9D9");

            }
            elements.Add(tipimage);
            elements.Add(tipText);
            elements.Add(restBtn);
            elements.Add(breakBtn);
            elements.Add(countDownText);


            data.Elements = elements;

            return data;
        }
    }
}
