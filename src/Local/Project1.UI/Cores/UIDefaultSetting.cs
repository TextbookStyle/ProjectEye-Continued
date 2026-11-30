using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Project1.UI.Cores
{
    /// <summary>
    /// UI默认设置
    /// </summary>
    public class UIDefaultSetting
    {
        public const string LanguageResourceKey = "InterfaceLanguage";

        internal static void ApplyTypography(Window window)
        {
            window.SetResourceReference(Window.FontFamilyProperty, SystemFonts.MessageFontFamilyKey);
            window.SetResourceReference(Window.FontWeightProperty, SystemFonts.MessageFontWeightKey);
            window.SetResourceReference(FrameworkElement.LanguageProperty, LanguageResourceKey);
            window.UseLayoutRounding = true;
            window.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        }
        /// <summary>
        /// 获取或设置主题名
        /// </summary>
        public static string DefaultThemeName { get; set; } = "Default";
        /// <summary>
        /// 获取或设置主题路径
        /// </summary>
        public static string DefaultThemePath { get; set; } = null;
        /// <summary>
        /// 获取或设置主题颜色
        /// </summary>
        public static string DefaultThemeColor { get; set; } = "#ffc83d";
        /// <summary>
        /// 获取主题全路径
        /// </summary>
        public static string DefaultThemeFullPath
        {
            get
            {
                return DefaultThemePath != null ? DefaultThemePath + DefaultThemeName : "/Project1.UI;component/Assets/Themes/" + DefaultThemeName;
            }
        }
    }
}
