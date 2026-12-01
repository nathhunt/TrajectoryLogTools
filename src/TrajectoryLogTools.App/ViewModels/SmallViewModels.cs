// SmallViewModels.cs - the start page, Add from folder and Settings.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrajectoryLogTools.Analysis;
using TrajectoryLogTools.App.Services;
using TrajectoryLogTools.Core;

namespace TrajectoryLogTools.App.ViewModels
{
    /// <summary>Shown while no log is open.</summary>
    public sealed class StartPageViewModel
    {
        public MainViewModel Main { get; }
        public StartPageViewModel(MainViewModel main) { Main = main; }
    }

    /// <summary>Adds the logs found in a folder (optionally with subfolders and a treatment date range).</summary>
    public partial class AddFromFolderViewModel : ObservableObject
    {
        [ObservableProperty] private string _folder = "";
        [ObservableProperty] private bool _includeSubfolders = true;
        /// <summary>By treatment date and time (shared with the v4.0 converter).</summary>
        public LogFilter Filter { get; } = new LogFilter();
        [ObservableProperty] private string _result = "";

        public List<LogFile> Found { get; private set; } = new List<LogFile>();

        public AddFromFolderViewModel(string folder)
        {
            Filter.Changed += (o, e) => Search();
            if (folder != null && Directory.Exists(folder)) { _folder = folder; Search(); }
        }

        partial void OnFolderChanged(string value) { Search(); }
        partial void OnIncludeSubfoldersChanged(bool value) { Search(); }

        [RelayCommand]
        void Browse()
        {
            string p = Dialogs.PickFolder("Folder with trajectory logs", Folder);
            if (p != null) Folder = p;
        }

        void Search()
        {
            Found = new List<LogFile>();
            string f = (Folder ?? "").Trim().Trim('"');
            if (f.Length == 0) { Result = ""; return; }
            if (!Directory.Exists(f)) { Result = "Folder not found."; return; }
            var settings = new FindSettings { FolderMode = true, Input = f, IncludeSubfolders = IncludeSubfolders };
            string error = Filter.ApplyTo(settings);
            if (error != null)
            {
                Result = error;
                OnPropertyChanged(nameof(CanAdd));
                return;
            }
            try
            {
                var unreadable = new List<string>();
                Found = LogFinder.Find(settings, unreadable);
                Result = Found.Count == 0 ? "No logs found." : Found.Count + (Found.Count == 1 ? " log found." : " logs found.");
                if (Found.Count > 200) Result += " That's a lot to open at once; consider a date range.";
                if (unreadable.Count > 0)
                    Result += " " + unreadable.Count + (unreadable.Count == 1 ? " subfolder" : " subfolders") +
                              " couldn't be searched (no access?), so logs in them aren't listed; the log has the details.";
            }
            catch (Exception ex)
            {
                Result = ex.Message;
                Core.AppLog.Error("Add from folder: finding the logs failed", ex, "Folder", f, "Include subfolders", IncludeSubfolders, "Filter", Filter.Describe());
            }
            OnPropertyChanged(nameof(CanAdd));
        }

        public bool CanAdd { get { return Found.Count > 0; } }
    }

    public partial class SettingsViewModel : ObservableObject
    {
        readonly MainViewModel _main;
        public string[] Themes { get; } = { "System", "Light", "Dark" };

        [ObservableProperty] private string _theme;
        /// <summary>0 IEC 61217, 1 Varian Standard.</summary>
        [ObservableProperty] private int _angleIndex;
        public string[] AngleChoices { get; } = { "IEC 61217 (default)", "Varian Standard" };
        [ObservableProperty] private string _mlcTolerance;
        [ObservableProperty] private string _gantryTolerance;
        [ObservableProperty] private string _muTolerance;
        // For everyone using this copy of the app (SharedSettings, beside the app)
        [ObservableProperty] private string _logFolder;
        [ObservableProperty] private int _logRetentionDays;
        public IReadOnlyList<KeyValuePair<int, string>> RetentionChoices { get { return Core.AppLog.RetentionChoices; } }
        /// <summary>Debug logging: off, for 1 or 7 days, until turned off (or as it is now).</summary>
        [ObservableProperty] private int _debugChoice;
        public IReadOnlyList<KeyValuePair<int, string>> DebugChoices { get; }
        public string DebugNow { get { return Core.AppLog.DebugEnabled ? "Debug logging is on now." : ""; } }
        public string LogWhere { get { return Core.AppLog.WhereText; } }
        public string DefaultLogFolder { get { return Core.AppLog.DefaultFolder; } }
        public string SharedFilePath { get { return SharedSettings.FilePath; } }
        /// <summary>The Logs settings apply to everyone: locked until Unlock is pressed.</summary>
        public SystemSettingsLock Lock { get; } = new SystemSettingsLock("the main app's settings for everyone (logs)");

        public SettingsViewModel(MainViewModel main)
        {
            _main = main;
            var s = AppSettings.Current;
            _theme = s.Theme;
            _angleIndex = Display.Angles == TrajectoryLogTools.Analysis.AngleScale.Varian ? 1 : 0;
            _mlcTolerance = Text(s.MlcToleranceMm);
            _gantryTolerance = Text(s.GantryToleranceDeg);
            _muTolerance = Text(s.MuTolerance);
            var shared = SharedSettings.Current;
            _logFolder = shared.LogFolder ?? "";
            _logRetentionDays = Core.AppLog.RetentionChoices.Any(c => c.Key == shared.LogRetentionDays) ? shared.LogRetentionDays : Core.AppLog.DefaultRetentionDays;
            int selected;
            DebugChoices = Core.AppLog.DebugChoicesFor(shared.DebugLoggingUntil, DateTime.Now, out selected);
            _debugChoice = selected;
        }

        [RelayCommand]
        void BrowseLogFolder()
        {
            string p = Dialogs.PickFolder("Folder for the logs (empty = the Logs folder beside the app)", Core.AppLog.Resolve(LogFolder));
            if (p != null) LogFolder = p;
        }

        [RelayCommand] void OpenLogFolder() { Dialogs.OpenFolder(Core.AppLog.Folder ?? Core.AppLog.Resolve(LogFolder)); }

        static string Text(double? v) { return v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : ""; }

        static double? Parse(string s) { return ComparisonRules.ParseTolerance(s); }


        /// <summary>Saves; returns false (with a message) if a tolerance isn't a number.</summary>
        public bool Save()
        {
            foreach (string t in new[] { MlcTolerance, GantryTolerance, MuTolerance })
                if (!string.IsNullOrWhiteSpace(t) && Parse(t) == null)
                {
                    Dialogs.Warn("Tolerances must be numbers greater than 0, or empty for none.");
                    return false;
                }
            var s = AppSettings.Current;
            if (s.Theme != Theme) s.ThemeChosen = true;
            s.Theme = Theme;
            Display.SetAngles(AngleIndex == 1 ? TrajectoryLogTools.Analysis.AngleScale.Varian : TrajectoryLogTools.Analysis.AngleScale.Iec);
            s.MlcToleranceMm = Parse(MlcTolerance);
            s.GantryToleranceDeg = Parse(GantryTolerance);
            s.MuTolerance = Parse(MuTolerance);
            s.Save();
            Core.AppLog.Info("Settings saved (this user): theme " + s.Theme + ", angles " + Display.AnglesName + ", tolerances MLC " +
                             (s.MlcToleranceMm?.ToString(CultureInfo.InvariantCulture) ?? "none") + " mm, gantry " +
                             (s.GantryToleranceDeg?.ToString(CultureInfo.InvariantCulture) ?? "none") + "°, MU " + (s.MuTolerance?.ToString(CultureInfo.InvariantCulture) ?? "none"));

            // the log settings are for everyone: saved only when changed (it needs write access to the app's folder)
            var shared = SharedSettings.Current;
            string folder = (LogFolder ?? "").Trim().Trim('"');
            DateTime? debugUntil = Core.AppLog.DebugUntilFor(DebugChoice, DateTime.Now, shared.DebugLoggingUntil);
            if (Lock.Unlocked && (!string.Equals(folder, (shared.LogFolder ?? "").Trim(), StringComparison.OrdinalIgnoreCase) || shared.LogRetentionDays != LogRetentionDays
                                  || debugUntil != shared.DebugLoggingUntil))
            {
                string oldFolder = shared.LogFolder;
                int oldDays = shared.LogRetentionDays;
                DateTime? oldDebug = shared.DebugLoggingUntil;
                shared.LogFolder = folder;
                shared.LogRetentionDays = LogRetentionDays;
                shared.DebugLoggingUntil = debugUntil;
                string error = shared.Save();
                if (error != null)
                {
                    shared.LogFolder = oldFolder;
                    shared.LogRetentionDays = oldDays;
                    shared.DebugLoggingUntil = oldDebug;
                    Dialogs.Warn(error + "\n\nYour own settings were saved.");
                    return true;
                }
                Core.AppLog.Reconfigure(shared.LogFolder, shared.LogRetentionDays);
                if (shared.DebugLoggingUntil != oldDebug) Core.AppLog.ConfigureDebug(shared.DebugLoggingUntil, TrajectoryLogTools.App.App.DebugForRun, SharedSettings.FilePath, AppSettings.FilePath);
                Core.AppLog.Info("Settings saved (everyone, " + SharedSettings.FilePath + "): log folder " + Core.AppLog.Resolve(shared.LogFolder) +
                                 ", logs kept " + shared.LogRetentionDays + " days, debug logging " + Core.AppLog.DebugUntilText(shared.DebugLoggingUntil, DateTime.Now));
            }
            return true;
        }

        [RelayCommand]
        void ClearRecent() { _main.ClearRecent(); }
    }
}
