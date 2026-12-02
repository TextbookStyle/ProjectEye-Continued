using ProjectEye.Core.Models.Statistic;
using ProjectEye.Core;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.Entity;
using System.Data.Entity.Core;
using System.Data.Entity.Infrastructure;
using System.Data.SQLite;
using System.IO;

namespace ProjectEye.Database
{
    public class StatisticContext : DbContext
    {
        private static readonly string databasePath = ResolveDatabasePath();
        private static readonly object writeLock = new object();

        /// <summary>
        /// 统计数据
        /// </summary>
        public DbSet<StatisticModel> Statistics { get; set; }
        public DbSet<EyeSegmentModel> EyeSegments { get; set; }
        /// <summary>
        /// 番茄数据
        /// </summary>
        public DbSet<Core.Models.Statistic.TomatoModel> Tomatos { get; set; }
        // public StatisticContext(string n)
        //: base("StatisticContext")
        // {
        //     DbConfiguration.SetConfiguration(new SQLiteConfiguration());
        // }
        public StatisticContext() : base(CreateConnection(), true)
        {
            DbConfiguration.SetConfiguration(new SQLiteConfiguration());
        }

        private static string ResolveDatabasePath()
        {
            var portablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "data.db");
            var previousPath = Path.GetFullPath(Path.Combine("Data", "data.db"));
            return !File.Exists(portablePath) && File.Exists(previousPath) ? previousPath : portablePath;
        }

        private static SQLiteConnection CreateConnection()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath));
            var settings = new SQLiteConnectionStringBuilder
            {
                DataSource = databasePath,
                DefaultTimeout = 2
            };
            return new SQLiteConnection(settings.ConnectionString);
        }

        internal static void Write(Action<StatisticContext> update)
        {
            lock (writeLock)
            {
                using (var db = new StatisticContext())
                {
                    update(db);
                    db.SaveChanges();
                }
            }
        }

        internal static List<T> ReadRows<T>(Func<StatisticContext, List<T>> read, bool allowUnavailable = true)
        {
            try
            {
                using (var db = new StatisticContext())
                {
                    return read(db);
                }
            }
            catch (Exception error) when (allowUnavailable && (error is DbException || error is EntityException ||
                error is DbUpdateException || error is IOException || error is UnauthorizedAccessException))
            {
                LogHelper.Warning(error.ToString());
                return new List<T>();
            }
        }

        protected override void OnModelCreating(DbModelBuilder modelBuilder)
        {
            var model = modelBuilder.Build(Database.Connection);
            new SQLiteBuilder(model).Handle();
        }
    }
}
