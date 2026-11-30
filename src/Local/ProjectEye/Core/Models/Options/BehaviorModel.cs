using System.Collections.ObjectModel;
using System.Xml.Serialization;

namespace ProjectEye.Core.Models.Options
{
    /// <summary>
    /// 行为模型
    /// </summary>
    [XmlRootAttribute("Behavior")]
    public class BehaviorModel
    {
        public const int MaximumReminderWaitSeconds = 300;
        private int reminderWaitSeconds = 30;

        public bool ResumeTimerAfterUnlock { get; set; }
        public bool UseCompactReminder { get; set; }
        public WorkSchedule WorkSchedule { get; set; } = new WorkSchedule();

        public int ReminderWaitSeconds
        {
            get => reminderWaitSeconds;
            set => reminderWaitSeconds = value >= 0 && value <= MaximumReminderWaitSeconds ? value : 30;
        }

        /// <summary>
        /// 全屏时跳过休息
        /// </summary>
        public bool IsFullScreenBreak { get; set; } = false;
        /// <summary>
        /// 是否启用进程跳过功能
        /// </summary>
        public bool IsBreakProgressList { get; set; } = false;
        /// <summary>
        /// 跳过进程名单
        /// </summary>
        public ObservableCollection<string> BreakProgressList { get; set; } = new ObservableCollection<string>();
        /// <summary>
        /// 是否禁用跳过休息（为true时将不允许跳过而是直接进入休息
        /// </summary>
        public bool IsDisabledSkip { get; set; } = false;
        /// <summary>
        /// 超时未选择时进入休息状态
        /// </summary>
        public bool IsHandleTimeoutRest { get; set; } = true;

    }
}
