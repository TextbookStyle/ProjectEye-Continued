using Project1.UI.Controls;
using Project1.UI.Controls.Enums;
using Project1.UI.Controls.Models;
using Project1.UI.Cores;
using ProjectEye.Core.Models.Options;
using ProjectEye.Core.Service;
using ProjectEye.Models;
using ProjectEye.Models.UI;
using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfAnimatedGif;

namespace ProjectEye.Views
{
    internal static class TipLayoutRenderer
    {
        private static readonly Regex Variables = new Regex(@"\{([^{}]+)\}");

        internal static Grid Create(UIDesignModel layout, TipModel state, FrameworkElement resourceOwner = null,
            ICommand rest = null, ICommand skip = null, ResourceDictionary previewTheme = null)
        {
            var panel = new Grid { ClipToBounds = true };
            if (previewTheme != null)
            {
                panel.Resources.MergedDictionaries.Add(previewTheme);
            }

            panel.Children.Add(new Border
            {
                Background = layout.ContainerAttr.Background,
                Opacity = layout.ContainerAttr.Opacity
            });

            foreach (var element in layout.Elements)
            {
                FrameworkElement visual;
                switch (element.Type)
                {
                    case DesignItemType.Text:
                        visual = CreateText(element, state);
                        break;
                    case DesignItemType.Button:
                        var caption = element.Text;
                        if (element.Command == "rest")
                        {
                            caption = SystemResourcesService.LocalizeDefaultText(caption, ThemeService.DefaultBreakStart, "Lang_DefaultBreakStart");
                        }
                        if (element.Command == "break")
                        {
                            caption = SystemResourcesService.LocalizeDefaultText(caption, ThemeService.DefaultBreakSkip, "Lang_DefaultBreakSkip");
                        }
                        var button = new Project1UIButton { Content = caption, FontSize = element.FontSize };
                        button.FontWeight = element.IsTextBold ? FontWeights.Bold : FontWeights.Normal;
                        if (element.Style != null)
                        {
                            button.Style = (resourceOwner ?? panel).TryFindResource(element.Style) as Style
                                ?? (resourceOwner ?? panel).TryFindResource("default") as Style;
                        }
                        if (element.Command == "rest" || element.Command == "break")
                        {
                            button.Command = element.Command == "rest" ? rest : skip;
                            button.SetBinding(UIElement.VisibilityProperty, StateBinding(state, nameof(TipModel.TakeButtonVisibility)));
                        }
                        visual = button;
                        break;
                    case DesignItemType.Image:
                        visual = CreateImage(element, previewTheme == null);
                        break;
                    default:
                        continue;
                }

                visual.Width = element.Width;
                visual.Height = element.Height;
                visual.Opacity = element.Opacity;
                visual.HorizontalAlignment = HorizontalAlignment.Left;
                visual.VerticalAlignment = VerticalAlignment.Top;
                visual.RenderTransform = new TranslateTransform(element.X, element.Y);
                panel.Children.Add(visual);
            }

            return panel;
        }

        internal static bool HasCountdown(string text)
        {
            return (text ?? string.Empty).IndexOf("{countdown}", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static string LocalizeReminderText(string text)
        {
            return SystemResourcesService.LocalizeDefaultText(text, StyleModel.DefaultBreakMessage, "Lang_DefaultBreakMessage");
        }

        private static TextBlock CreateText(ElementModel element, TipModel state)
        {
            var text = new TextBlock
            {
                Foreground = element.TextColor,
                TextWrapping = TextWrapping.Wrap,
                FontSize = element.FontSize,
                FontWeight = element.IsTextBold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = element.TextAlignment == 1 ? TextAlignment.Center :
                    element.TextAlignment == 2 ? TextAlignment.Right : TextAlignment.Left
            };
            if (HasCountdown(element.Text))
            {
                text.SetBinding(UIElement.VisibilityProperty, StateBinding(state, nameof(TipModel.CountDownVisibility)));
            }

            var content = LocalizeReminderText(element.Text) ?? string.Empty;
            var offset = 0;
            foreach (Match match in Variables.Matches(content))
            {
                text.Inlines.Add(content.Substring(offset, match.Index - offset));
                var run = new Run();
                BindingOperations.SetBinding(run, Run.TextProperty, StateBinding(state, match.Groups[1].Value.ToUpperInvariant()));
                text.Inlines.Add(run);
                offset = match.Index + match.Length;
            }
            text.Inlines.Add(content.Substring(offset));
            return text;
        }

        private static Image CreateImage(ElementModel element, bool animate)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            try
            {
                var source = new BitmapImage(new Uri(element.Image, UriKind.RelativeOrAbsolute));
                if (animate)
                {
                    ImageBehavior.SetAnimatedSource(image, source);
                }
                else
                {
                    image.Source = source;
                }
            }
            catch (Exception)
            {
                image.Source = BitmapImager.Load("pack://application:,,,/Project1.UI;component/Assets/Images/sunglasses.png");
            }
            return image;
        }

        private static Binding StateBinding(TipModel state, string property)
        {
            return new Binding(property) { Source = state, Mode = BindingMode.OneWay };
        }
    }
}
