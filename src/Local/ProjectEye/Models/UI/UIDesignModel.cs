using Project1.UI.Controls.Models;
using System.Collections.Generic;
using System;
using System.Linq;
using Project1.UI.Controls.Enums;

namespace ProjectEye.Models.UI
{
    public class UIDesignModel
    {
        public double LayoutWidth { get; set; }
        public double LayoutHeight { get; set; }

        /// <summary>
        /// 容器属性
        /// </summary>
        public ContainerModel ContainerAttr { get; set; }
        /// <summary>
        /// 元素集合
        /// </summary>
        public List<ElementModel> Elements { get; set; }

        internal ElementModel FindReminderText()
        {
            return Elements.FirstOrDefault(element => element.Type == DesignItemType.Text &&
                (element.Text ?? string.Empty).IndexOf("{countdown}", StringComparison.OrdinalIgnoreCase) < 0);
        }

        internal void FitToScreen(double width, double height)
        {
            if (Elements.Count == 0 || (LayoutWidth == width && LayoutHeight == height))
            {
                return;
            }

            var previousWidth = LayoutWidth;
            var previousHeight = LayoutHeight;
            if (previousWidth <= 0 || previousHeight <= 0)
            {
                // Older versions wrote their default layout without recording the screen size.
                var image = Elements.FirstOrDefault(element => element.Type == DesignItemType.Image &&
                    element.Width == 272 && element.Height == 187);
                var countdown = Elements.FirstOrDefault(element => element.Text == "{countdown}");
                var rest = Elements.FirstOrDefault(element => element.Command == "rest");
                if (image != null && countdown != null && rest != null &&
                    Math.Abs(image.X + image.Width / 2 - (countdown.X + countdown.Width / 2)) < 1 &&
                    Math.Abs(image.X + image.Width / 2 - (rest.X + rest.Width + 5)) < 1)
                {
                    previousWidth = 2 * image.X + image.Width;
                    previousHeight = image.Y / .24;
                    if (countdown.Width == 100 && countdown.FontSize == 50 && countdown.TextAlignment == 0)
                    {
                        countdown.TextAlignment = 1;
                    }
                }
            }

            var left = Elements.Min(element => element.X);
            var top = Elements.Min(element => element.Y);
            var groupWidth = Elements.Max(element => element.X + element.Width) - left;
            var groupHeight = Elements.Max(element => element.Y + element.Height) - top;
            var scale = Math.Min(1, Math.Min(width / Math.Max(groupWidth, 1), height / Math.Max(groupHeight, 1)));
            var offsetX = previousWidth > 0 ? (width - previousWidth) / 2 : 0;
            var offsetY = previousHeight > 0 ? (height - previousHeight) / 2 : 0;
            var targetLeft = Math.Max(0, Math.Min(left + offsetX + groupWidth * (1 - scale) / 2, width - groupWidth * scale));
            var targetTop = Math.Max(0, Math.Min(top + offsetY + groupHeight * (1 - scale) / 2, height - groupHeight * scale));

            foreach (var element in Elements)
            {
                element.X = targetLeft + (element.X - left) * scale;
                element.Y = targetTop + (element.Y - top) * scale;
                element.Width *= scale;
                element.Height *= scale;
                if (element.FontSize > 0)
                {
                    element.FontSize = Math.Max(1, element.FontSize * scale);
                }
            }
        }
    }
}
