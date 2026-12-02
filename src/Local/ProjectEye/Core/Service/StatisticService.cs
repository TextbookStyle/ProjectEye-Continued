using ProjectEye.Core.Models.Statistic;
using ProjectEye.Database;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ProjectEye.Core.Service
{
    /// <summary>
    /// 统计类型
    /// </summary>
    public enum StatisticType
    {
        /// <summary>
        /// 用眼时长
        /// </summary>
        WorkingTime,
        /// <summary>
        /// 休息时长
        /// </summary>
        ResetTime,
        /// <summary>
        /// 跳过次数
        /// </summary>
        SkipCount
    }
    /// <summary>
    /// 统计 Service
    /// 记录和管理用眼统计数据
    /// </summary>
    public class StatisticService : IService
    {
        /// <summary>
        /// 是否迁移到了SQLite，用于旧用户迁移判断
        /// </summary>
        public bool IsMigrated { get; set; } = false;
        private readonly string xmlPath;
        private readonly BackgroundWorkerService backgroundWorker;
        private XmlExtensions xml;
        /// <summary>
        /// 统计数据锁
        /// </summary>
        private readonly object statisticLocker = new object();
        private readonly Dictionary<DateTime, DailyChanges> pending = new Dictionary<DateTime, DailyChanges>();
        private readonly Dictionary<string, EyeSegmentModel> pendingTimeline = new Dictionary<string, EyeSegmentModel>();
        private bool saveQueued;
        //存放文件夹
        private readonly string dir = "Data";
        //统计数据
        /// <summary>
        /// 统计数据（旧版本使用的XML文件存放，仅用于迁移以后不再使用）
        /// </summary>
        private StatisticListModel statisticList;

        /// <summary>
        /// 今日数据
        /// </summary>
        private StatisticModel savedToday;
        /// <summary>
        /// 工作时间测量器
        /// </summary>
        private readonly Stopwatch workWatcher = new Stopwatch();
        private readonly Stopwatch sessionWatcher = new Stopwatch();
        private DateTime sessionStart;
        private DateTime lastSessionDay;
        private int intervalBeforeRest;
        private DateTime intervalDate;
        private TimelineClock eyeSegment;
        private TimelineClock restSegment;

        internal sealed class TimelineSlice
        {
            public DateTimeOffset Start { get; set; }
            public DateTimeOffset End { get; set; }
            public EyeSegmentKind Kind { get; set; }
            public bool Active { get; set; }
            public bool CompletedHere { get; set; }
        }

        private sealed class TimelineClock
        {
            public readonly string Key = Guid.NewGuid().ToString("N");
            public readonly DateTime StartedUtc = DateTime.UtcNow;
            public readonly Stopwatch Timer = Stopwatch.StartNew();
        }

        private double cacheWorkTotalMinutes;

        private struct DailyChanges
        {
            public double WorkingTime;
            public double ResetTime;
            public int SkipCount;
            public int TomatoCount;
            public int TomatoRestarts;
            public int LongestSessionSeconds;
            public int CompletedIntervalSeconds;
            public int CompletedIntervals;

            public bool HasEyeData => WorkingTime != 0 || ResetTime != 0 || SkipCount != 0 ||
                LongestSessionSeconds != 0 || CompletedIntervals != 0;
            public bool HasTomatoData => TomatoCount != 0 || TomatoRestarts != 0;
        }

        public StatisticService(BackgroundWorkerService backgroundWorker)
        {
            this.backgroundWorker = backgroundWorker;
            statisticList = new StatisticListModel();
            statisticList.Data = new List<StatisticModel>();
            xmlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                dir,
                "statistic.xml");
        }


        public void Init()
        {
            backgroundWorker.Enqueue(MigrateXMLDataToDb);
            backgroundWorker.Enqueue(() =>
            {
                var date = DateTime.Today;
                CreateMonthlyItems(date);
                using (var db = new StatisticContext())
                {
                    var saved = db.Statistics.FirstOrDefault(item => item.Date == date);
                    lock (statisticLocker)
                    {
                        savedToday = saved;
                    }
                }
            });

            //开始计时
            ResetStatisticTime();
        }

        //new code
        #region 迁移数据，从xml到sqlite。下一个版本将弃用 ：）
        /// <summary>
        /// 迁移数据，从xml到sqlite。下一个版本将弃用 ：）
        /// </summary>
        private void MigrateXMLDataToDb()
        {

            if (File.Exists(xmlPath))
            {
                //需要迁移
                xml = new XmlExtensions(xmlPath);

                var data = xml.ToModel(typeof(StatisticListModel));
                if (data != null)
                {
                    statisticList = data as StatisticListModel;

                    if (statisticList != null && statisticList.Data != null && statisticList.Data.Count > 0)
                    {
                        StatisticContext.Write(db =>
                        {
                            db.Statistics.AddRange(statisticList.Data);
                        });
                        //备份数据文件
                        File.Copy(xmlPath, xmlPath + ".migrate.backup");
                        //删除原数据文件
                        File.Delete(xmlPath);
                        //迁移标记文件，在用户收到迁移提示后将删除
                        File.WriteAllText(xmlPath + ".migrate.mark", "");
                    }

                }
            }


            //迁移判断
            IsMigrated = File.Exists(xmlPath + ".migrate.mark");

        }
        public void MigrateDone()
        {
            if (File.Exists(xmlPath + ".migrate.mark"))
            {
                File.Delete(xmlPath + ".migrate.mark");
                IsMigrated = false;
            }
        }
        #endregion

        #region 创建本月数据
        /// <summary>
        /// 创建本月的数据
        /// </summary>
        private void CreateMonthlyItems(DateTime dateTime)
        {
            int days = DateTime.DaysInMonth(dateTime.Year, dateTime.Month);
            int today = dateTime.Day;
            StatisticContext.Write(db =>
            {
                for (int i = 0; i < days; i++)
                {
                    var date = dateTime.AddDays(-today + (i + 1)).Date;
                    if (db.Statistics.Where(m => m.Date == date).Count() == 0)
                    {
                        //补上缺少的日期
                        db.Statistics.Add(new StatisticModel()
                        {
                            Date = date,
                            ResetTime = 0,
                            SkipCount = 0,
                            WorkingTime = 0
                        });
                    }
                }
            });
        }
        #endregion

        #region 更新今日统计数据
        /// <summary>
        /// 更新今日统计数据(叠加)
        /// </summary>
        /// <param name="type">统计类型</param>
        /// <param name="value">增加的值(可以为负数)</param>
        public void Add(StatisticType type, double value)
        {
            var date = DateTime.Today;
            lock (statisticLocker)
            {
                pending.TryGetValue(date, out var changes);
                switch (type)
                {
                    case StatisticType.WorkingTime:
                        changes.WorkingTime += value;
                        break;
                    case StatisticType.ResetTime:
                        changes.ResetTime = Math.Round(changes.ResetTime + value / 60, 2);
                        break;
                    case StatisticType.SkipCount:
                        changes.SkipCount += (int)value;
                        break;
                }
                pending[date] = changes;
            }
        }

        internal void RecordTomato(bool restart)
        {
            var date = DateTime.Today;
            lock (statisticLocker)
            {
                pending.TryGetValue(date, out var changes);
                if (restart)
                {
                    changes.TomatoRestarts++;
                }
                else
                {
                    changes.TomatoCount++;
                }
                pending[date] = changes;
            }
        }
        #endregion

        #region 数据持久化
        /// <summary>
        /// 数据持久化
        /// </summary>
        public void Save()
        {
            lock (statisticLocker)
            {
                if (saveQueued || (pending.Count == 0 && pendingTimeline.Count == 0))
                {
                    return;
                }
                saveQueued = true;
            }
            backgroundWorker.Enqueue(SavePendingChanges);
        }

        private void SavePendingChanges()
        {
            Dictionary<DateTime, DailyChanges> changesToSave;
            EyeSegmentModel[] timelineToSave;
            lock (statisticLocker)
            {
                saveQueued = false;
                if (pending.Count == 0 && pendingTimeline.Count == 0)
                {
                    return;
                }
                changesToSave = new Dictionary<DateTime, DailyChanges>(pending);
                timelineToSave = pendingTimeline.Values.ToArray();
            }

            StatisticModel saved = null;
            var today = DateTime.Today;
            StatisticContext.Write(db =>
            {
                foreach (var segment in timelineToSave)
                {
                    var row = db.EyeSegments.FirstOrDefault(item => item.SegmentKey == segment.SegmentKey)
                        ?? db.EyeSegments.Add(new EyeSegmentModel { SegmentKey = segment.SegmentKey, StartUtc = segment.StartUtc });
                    row.EndUtc = segment.EndUtc;
                    row.Kind = segment.Kind;
                }
                foreach (var entry in changesToSave)
                {
                    var date = entry.Key;
                    var changes = entry.Value;
                    if (changes.HasEyeData)
                    {
                        var item = db.Statistics.FirstOrDefault(row => row.Date == date)
                            ?? db.Statistics.Add(new StatisticModel { Date = date });
                        item.WorkingTime += changes.WorkingTime;
                        item.ResetTime = Math.Round(item.ResetTime + changes.ResetTime, 2);
                        item.SkipCount += changes.SkipCount;
                        item.LongestSessionSeconds = Math.Max(item.LongestSessionSeconds, changes.LongestSessionSeconds);
                        item.CompletedIntervalSeconds += changes.CompletedIntervalSeconds;
                        item.CompletedIntervals += changes.CompletedIntervals;
                        if (date == today)
                        {
                            saved = item;
                        }
                    }
                    if (changes.HasTomatoData)
                    {
                        var item = db.Tomatos.FirstOrDefault(row => row.Date == date)
                            ?? db.Tomatos.Add(new TomatoModel { Date = date });
                        item.TomatoCount += changes.TomatoCount;
                        item.RestartCount += changes.TomatoRestarts;
                    }
                }
            });

            lock (statisticLocker)
            {
                foreach (var segment in timelineToSave)
                {
                    if (pendingTimeline.TryGetValue(segment.SegmentKey, out var latest) && ReferenceEquals(latest, segment))
                        pendingTimeline.Remove(segment.SegmentKey);
                }
                if (saved != null)
                {
                    savedToday = saved;
                }
                // 只清除已写入的增量，保留写入过程中新增的记录。
                foreach (var entry in changesToSave)
                {
                    var remaining = pending[entry.Key];
                    var savedChanges = entry.Value;
                    remaining.WorkingTime -= savedChanges.WorkingTime;
                    remaining.ResetTime = Math.Round(remaining.ResetTime - savedChanges.ResetTime, 2);
                    remaining.SkipCount -= savedChanges.SkipCount;
                    remaining.TomatoCount -= savedChanges.TomatoCount;
                    remaining.TomatoRestarts -= savedChanges.TomatoRestarts;
                    if (remaining.LongestSessionSeconds <= savedChanges.LongestSessionSeconds)
                        remaining.LongestSessionSeconds = 0;
                    remaining.CompletedIntervalSeconds -= savedChanges.CompletedIntervalSeconds;
                    remaining.CompletedIntervals -= savedChanges.CompletedIntervals;
                    if (remaining.HasEyeData || remaining.HasTomatoData)
                    {
                        pending[entry.Key] = remaining;
                    }
                    else
                    {
                        pending.Remove(entry.Key);
                    }
                }
            }
        }

        internal bool HasPendingChanges
        {
            get
            {
                lock (statisticLocker)
                {
                    return pending.Count != 0 || pendingTimeline.Count != 0;
                }
            }
        }
        #endregion

        #region 计算获得用眼时长
        /// <summary>
        /// 计算获得用眼时长
        /// </summary>
        /// <returns>返回开始统计到当前的总分钟数</returns>
        public double GetCalculateUseEyeMinutes()
        {
            return workWatcher.Elapsed.TotalMinutes;
        }
        #endregion

        #region 统计用眼时长数据
        /// <summary>
        /// 统计用眼时长数据
        /// </summary>
        public void StatisticUseEyeData()
        {
            lock (statisticLocker)
            {
                double use = GetCalculateUseEyeMinutes() + cacheWorkTotalMinutes;
                double workTotalHours = use / 60;
                if (workTotalHours < 0.1)
                {
                    cacheWorkTotalMinutes = use;
                }
                else
                {
                    //增加统计
                    Add(StatisticType.WorkingTime, Math.Round(workTotalHours, 2));
                    cacheWorkTotalMinutes = 0;
                }
                //重置统计时间
                ResetStatisticTime();
            }
        }
        #endregion

        #region 重置统计时间
        /// <summary>
        /// 重置统计时间
        /// </summary>
        public void ResetStatisticTime()
        {
            workWatcher.Restart();
        }

        internal void BeginEyeSession()
        {
            if (sessionWatcher.IsRunning) return;
            sessionStart = DateTime.Now;
            lastSessionDay = sessionStart.Date;
            sessionWatcher.Restart();
            eyeSegment = new TimelineClock();
        }

        internal void CheckpointEyeSession()
        {
            CheckpointTimeline();
            if (!sessionWatcher.IsRunning) return;
            var end = sessionStart + sessionWatcher.Elapsed;
            lock (statisticLocker)
            {
                // Credit the longest continuous span separately to each local calendar day.
                for (var date = lastSessionDay; date <= end.Date; date = date.AddDays(1))
                {
                    var start = date > sessionStart ? date : sessionStart;
                    var stop = date == end.Date ? end : date.AddDays(1);
                    int seconds = (int)(stop - start).TotalSeconds;
                    if (seconds == 0) continue;
                    pending.TryGetValue(date, out var changes);
                    changes.LongestSessionSeconds = Math.Max(changes.LongestSessionSeconds, seconds);
                    pending[date] = changes;
                }
                lastSessionDay = end.Date;
            }
        }

        internal void EndEyeSession(bool beginningRest = false)
        {
            bool wasTracking = sessionWatcher.IsRunning;
            CheckpointEyeSession();
            eyeSegment = null;
            FinishRecordedRest(EyeSegmentKind.InterruptedRest);
            intervalBeforeRest = beginningRest ? (int)sessionWatcher.Elapsed.TotalSeconds : 0;
            intervalDate = DateTime.Today;
            sessionWatcher.Reset();
            if (beginningRest && wasTracking) BeginRecordedRest();
        }

        internal void CompleteEyeRest()
        {
            FinishRecordedRest(EyeSegmentKind.CompletedRest);
            if (intervalBeforeRest == 0) return;
            lock (statisticLocker)
            {
                pending.TryGetValue(intervalDate, out var changes);
                changes.CompletedIntervalSeconds += intervalBeforeRest;
                changes.CompletedIntervals++;
                pending[intervalDate] = changes;
                intervalBeforeRest = 0;
            }
        }

        internal void BeginRecordedRest()
        {
            if (restSegment == null) restSegment = new TimelineClock();
        }

        private void FinishRecordedRest(EyeSegmentKind result)
        {
            RecordSegment(restSegment, result);
            restSegment = null;
        }

        private void CheckpointTimeline()
        {
            RecordSegment(eyeSegment, EyeSegmentKind.Screen);
            RecordSegment(restSegment, EyeSegmentKind.Rest);
        }

        private void RecordSegment(TimelineClock clock, EyeSegmentKind kind)
        {
            if (clock == null || clock.Timer.Elapsed < TimeSpan.FromSeconds(1)) return;
            var segment = new EyeSegmentModel
            {
                SegmentKey = clock.Key, StartUtc = clock.StartedUtc, EndUtc = clock.StartedUtc + clock.Timer.Elapsed, Kind = kind
            };
            lock (statisticLocker) pendingTimeline[clock.Key] = segment;
        }

        internal List<TimelineSlice> ReadTimeline(DateTime date)
        {
            CheckpointTimeline();
            var start = date.Date.ToUniversalTime();
            var end = date.Date.AddDays(1).ToUniversalTime();
            EyeSegmentModel[] unwritten;
            lock (statisticLocker)
                unwritten = pendingTimeline.Values.Where(row => row.StartUtc < end && row.EndUtc > start).ToArray();
            var stored = StatisticContext.ReadRows(db =>
                db.EyeSegments.Where(row => row.StartUtc < end && row.EndUtc > start).ToList());
            var rows = stored.ToDictionary(row => row.SegmentKey);
            foreach (var row in unwritten)
            {
                if (!rows.TryGetValue(row.SegmentKey, out var written) || written.EndUtc <= row.EndUtc)
                    rows[row.SegmentKey] = row;
            }
            return rows.Values.OrderBy(row => row.StartUtc).Select(row =>
            {
                bool active = (row.SegmentKey == eyeSegment?.Key || row.SegmentKey == restSegment?.Key) && row.EndUtc < end;
                return new TimelineSlice
                {
                    Start = UtcOffset(row.StartUtc < start ? start : row.StartUtc),
                    End = UtcOffset(row.EndUtc > end ? end : row.EndUtc),
                    Kind = !active && row.Kind == EyeSegmentKind.Rest ? EyeSegmentKind.InterruptedRest : row.Kind,
                    Active = active,
                    CompletedHere = row.Kind == EyeSegmentKind.CompletedRest && row.EndUtc <= end
                };
            }).ToList();
        }

        private static DateTimeOffset UtcOffset(DateTime value) => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
        #endregion

        #region 获取今日数据
        public StatisticModel GetTodayData()
        {
            var date = DateTime.Today;
            lock (statisticLocker)
            {
                pending.TryGetValue(date, out var changes);
                var saved = savedToday?.Date == date ? savedToday : null;
                return new StatisticModel
                {
                    ID = saved?.ID ?? 0,
                    Date = date,
                    WorkingTime = (saved?.WorkingTime ?? 0) + changes.WorkingTime,
                    ResetTime = Math.Round((saved?.ResetTime ?? 0) + changes.ResetTime, 2),
                    SkipCount = (saved?.SkipCount ?? 0) + changes.SkipCount,
                    LongestSessionSeconds = Math.Max(saved?.LongestSessionSeconds ?? 0, changes.LongestSessionSeconds),
                    CompletedIntervalSeconds = (saved?.CompletedIntervalSeconds ?? 0) + changes.CompletedIntervalSeconds,
                    CompletedIntervals = (saved?.CompletedIntervals ?? 0) + changes.CompletedIntervals
                };
            }
        }
        #endregion

        internal List<StatisticModel> ReadDashboard(DateTime start, DateTime end)
        {
            CheckpointEyeSession();
            var rows = StatisticContext.ReadRows(db =>
                db.Statistics.Where(row => row.Date >= start && row.Date < end).ToList());
            lock (statisticLocker)
            {
                // Today's cached row and pending counters are updated together by the writer.
                var today = DateTime.Today;
                if (today >= start && today < end)
                {
                    if (savedToday == null && !pending.ContainsKey(today)) return rows;
                    rows.RemoveAll(row => row.Date == today);
                    rows.Add(GetTodayData());
                }
            }
            return rows;
        }

        #region 获取某月的数据
        /// <summary>
        /// 获取某月的数据
        /// </summary>
        /// <param name="year">年</param>
        /// <param name="month">月</param>
        /// <returns></returns>
        public List<StatisticModel> GetData(int year = 0, int month = 0, bool allowUnavailable = true)
        {
            if (year == 0)
            {
                year = DateTime.Now.Year;
            }
            if (month == 0)
            {
                month = DateTime.Now.Month;
            }
            return StatisticContext.ReadRows(db =>
                db.Statistics.Where(m => m.Date.Year == year && m.Date.Month == month).OrderBy(m => m.Date).ToList(),
                allowUnavailable);
        }
        #endregion

        #region 查找日期范围内的数据
        /// <summary>
        /// 查找范围内的数据
        /// </summary>
        /// <param name="startDate">开始日期</param>
        /// <param name="endDate">结束日期</param>
        /// <returns></returns>
        public List<StatisticModel> GetData(DateTime startDate, DateTime endDate)
        {
            startDate = startDate.AddDays(-1);
            return StatisticContext.ReadRows(db =>
            {
                if (db.Statistics.Where(m => m.Date == endDate.Date).Count() == 0)
                {
                    CreateMonthlyItems(endDate);
                }
                return db.Statistics.Where(m => m.Date > startDate && m.Date <= endDate).OrderBy(m => m.Date).ToList();
            });
        }
        #endregion

    }
}
