// MainViewModel.cs - the converter's one window: where the logs come from (the default folder,
// filtered by treatment date and time, or files chosen one by one), the compact list of what will be converted,
// where they go, and Convert. The plan and the conversion are TrajectoryLogTools.Core.V4Batch.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrajectoryLogTools.Core;
using TrajectoryLogTools.Wpf;

namespace TrajectoryLogTools.Converter
{
    /// <summary>A log in the list.</summary>
    public partial class LogRow : ObservableObject
    {
        public V4BatchItem Item { get; }
        public string Treated { get { return Fmt.DateTimeMinutes(Item.Date); } }
        public string File { get { return Item.FileName; } }
        public string Folder { get { return Item.RelativeDir.Length == 0 ? "" : Item.RelativeDir; } }
        public string Plan
        {
            get
            {
                var parts = new[] { Item.PatientId, Item.PlanName, Item.FieldsText }.Where(s => !string.IsNullOrWhiteSpace(s));
                return string.Join(" · ", parts);
            }
        }
        public string Version { get { return Item.Version.Length > 0 ? "v" + Item.Version : ""; } }
        public bool CanConvert { get { return Item.WillConvert; } }

        /// <summary>Ticked: convert it (logs that can't be converted can't be ticked).</summary>
        [ObservableProperty] private bool _include;
        [ObservableProperty] private string _status;
        /// <summary>"neutral", "running", "ok", "caution" or "critical".</summary>
        [ObservableProperty] private string _statusKind = "neutral";
        /// <summary>Being converted now (highlighted, and kept in view).</summary>
        [ObservableProperty] private bool _isCurrent;
        /// <summary>Shown under the row when it is selected: why it failed, or that it needed a second write ("" for none).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDetail))]
        private string _detail = "";
        public bool HasDetail { get { return !string.IsNullOrEmpty(Detail); } }
        /// <summary>What the last conversion of it did.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Failed))]
        private RowOutcome _outcome;
        public bool Failed { get { return Outcome == RowOutcome.Failed; } }
        /// <summary>Converted when the user retried it (after it had failed).</summary>
        public bool OnRetry { get; set; }

        public LogRow(V4BatchItem item)
        {
            Item = item;
            _include = item.WillConvert;
            if (item.State == V4BatchState.DamagedOutput) { _status = "Damaged: will redo"; _statusKind = "caution"; _detail = Capitalise(item.Reason) + "."; }
            else
            {
                _status = item.WillConvert ? (item.IsKvImaging ? "To convert (kV imaging (CBCT) log)" : "To convert") : Capitalise(item.Reason);
                _statusKind = item.WillConvert ? "neutral" : item.State == V4BatchState.AlreadyConverted || item.State == V4BatchState.NotV51 || item.State == V4BatchState.Imaging ? "neutral" : "caution";
                if (item.State == V4BatchState.OutputInUse) { _status = "In use: can't check"; _detail = Capitalise(item.Reason) + "."; }
            }
        }

        /// <summary>The reason with a capital first letter, except a unit such as "kV".</summary>
        static string Capitalise(string reason)
        {
            if (string.IsNullOrEmpty(reason) || reason.StartsWith("kV", StringComparison.Ordinal)) return reason;
            return char.ToUpper(reason[0]) + reason.Substring(1);
        }
    }

    public enum RowOutcome { None, Converted, Skipped, Failed, Cancelled }

    public partial class MainViewModel : ObservableObject
    {
        ConverterSettings _settings;

        // ---- where from ----
        /// <summary>True: the logs of the input folder (filtered); false: the files chosen (<see cref="ChosenFiles"/>).</summary>
        [ObservableProperty] private bool _folderMode = true;
        [ObservableProperty] private string _inputFolder = "";
        [ObservableProperty] private bool _includeSubfolders;
        /// <summary>Leave kV imaging (CBCT) logs out (they stay listed under the logs that won't be converted).</summary>
        [ObservableProperty] private bool _leaveOutImaging = true;
        /// <summary>The logs chosen with Choose files… / Add files… (or dropped on the window), each once.</summary>
        public ObservableCollection<string> ChosenFiles { get; } = new ObservableCollection<string>();
        public LogFilter Filter { get; } = new LogFilter();

        // ---- where to ----
        [ObservableProperty] private string _outputFolder = "";
        [ObservableProperty] private bool _overwrite;

        // ---- the list ----
        public ObservableCollection<LogRow> Rows { get; } = new ObservableCollection<LogRow>();
        List<LogRow> _all = new List<LogRow>();
        [ObservableProperty] private bool _showSkipped;
        /// <summary>The list fills the window (From / To hidden), for reviewing a long list.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ExpandIcon), nameof(ExpandText), nameof(ShowFromTo), nameof(ShowFolded))]
        private bool _listExpanded;
        public string ExpandIcon { get { return ListExpanded ? "\uE73F" : "\uE740"; } }   // back to window / full screen
        public string ExpandText { get { return ListExpanded ? "Show From / To" : "Expand list"; } }
        [ObservableProperty] private bool _isSearching;
        [ObservableProperty] private string _listSummary = "";
        [ObservableProperty] private string _message = "";

        // ---- converting ----
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowPanel), nameof(Title), nameof(TaskbarState), nameof(TaskbarValue), nameof(ShowFromTo), nameof(ShowFolded))]
        private bool _isBusy;
        [ObservableProperty] private double _progress;
        /// <summary>A one-line summary of the last conversion (for the app log).</summary>
        [ObservableProperty] private string _result = "";
        /// <summary>A conversion has finished and its result panel is showing.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowPanel), nameof(TaskbarState), nameof(TaskbarValue), nameof(ShowFromTo), nameof(ShowFolded), nameof(ShowRetry), nameof(ShowConvert))]
        private bool _isDone;

        // the status panel above the buttons: progress while converting, then the result
        [ObservableProperty] private string _panelTitle = "";
        /// <summary>After the title: "35 % · 6 converted · 0 failed", or "in 0:14 · details in the log".</summary>
        [ObservableProperty] private string _panelDetail = "";
        /// <summary>The tooltip of the status: the output folder, or the app log's path when any failed.</summary>
        [ObservableProperty] private string _panelTooltip = "";
        /// <summary>"running", "ok", "failed" or "cancelled": the panel's colour and icon.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PanelIcon), nameof(TaskbarState))]
        private string _panelKind = "running";
        public string PanelIcon { get { return PanelKind == "ok" ? "\uE73E" : PanelKind == "failed" ? "\uE7BA" : "\uE711"; } }   // check, warning, cross
        public bool ShowPanel { get { return IsBusy || IsDone; } }

        // While converting and after, From and To fold to one line (FromSummary, ToSummary) so the list
        // has the room; Edit (or closing the result) opens them again.
        public bool ShowFromTo { get { return !ListExpanded && !ShowPanel; } }
        public bool ShowFolded { get { return !ListExpanded && ShowPanel; } }
        [ObservableProperty] private string _fromSummary = "";
        [ObservableProperty] private string _toSummary = "";
        /// <summary>The bar, in parts: converted (or skipped), failed, not yet done.</summary>
        [ObservableProperty] private GridLength _barDone = new GridLength(0, GridUnitType.Star);
        [ObservableProperty] private GridLength _barFailed = new GridLength(0, GridUnitType.Star);
        [ObservableProperty] private GridLength _barLeft = new GridLength(1, GridUnitType.Star);
        [ObservableProperty] private bool _isCancelling;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowFailedText))]
        private bool _failedOnly;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowFailedText), nameof(HasFailed), nameof(ShowRetry), nameof(ShowConvert), nameof(RetryFailedText))]
        private int _failedCount;
        public bool HasFailed { get { return FailedCount > 0; } }
        /// <summary>After a conversion with failures, the main button retries them instead of converting.</summary>
        public bool ShowRetry { get { return IsDone && FailedCount > 0; } }
        public bool ShowConvert { get { return !ShowRetry; } }
        public string RetryFailedText { get { return "↻ Retry " + FailedCount + " failed"; } }
        /// <summary>"1 retried" (needed a second write) and / or "1 on retry" (retried by the user), beside the result; "" for none.</summary>
        [ObservableProperty] private string _panelBadge = "";
        public string ShowFailedText { get { return FailedOnly ? "Show all" : "Show failed (" + FailedCount + ")"; } }
        /// <summary>Raised when a conversion ends (the window flashes in the taskbar if it isn't in front).</summary>
        public event EventHandler Finished;
        /// <summary>Raised when the row being converted changes (the window scrolls it into view).</summary>
        public event EventHandler<LogRow> CurrentRowChanged;
        HashSet<LogRow> _failedRows = new HashSet<LogRow>();
        /// <summary>The logs of the last conversion (what the result and Retry are about).</summary>
        List<LogRow> _batch = new List<LogRow>();
        string _batchOutput = "";
        /// <summary>Replace as it was for the batch: a retry doesn't replace good files unless the batch did.</summary>
        bool _batchOverwrite;
        bool _cancel;
        int _doneCount, _totalCount;

        string BaseTitle { get; } = "Trajectory Log Converter " + AppVersion.Version;
        /// <summary>"Converting 3/7 – Trajectory Log Converter 1.1.2" while converting, so it shows from another window.</summary>
        public string Title { get { return IsBusy && _totalCount > 0 ? "Converting " + Math.Min(_doneCount + 1, _totalCount) + "/" + _totalCount + " – " + BaseTitle : BaseTitle; } }

        /// <summary>The taskbar button: fills as it goes, red at the end if anything failed.</summary>
        public System.Windows.Shell.TaskbarItemProgressState TaskbarState
        {
            get
            {
                if (IsBusy) return System.Windows.Shell.TaskbarItemProgressState.Normal;
                if (IsDone && PanelKind == "failed") return System.Windows.Shell.TaskbarItemProgressState.Error;
                return System.Windows.Shell.TaskbarItemProgressState.None;
            }
        }
        public double TaskbarValue { get { return IsBusy ? Progress / 100.0 : 1.0; } }
        partial void OnProgressChanged(double value) { OnPropertyChanged(nameof(TaskbarValue)); }

        /// <summary>Version, and where and on what the app is running (handy when checking a new workstation).</summary>
        public string EnvironmentText { get { return AppVersion.EnvironmentText; } }

        public string FixedOptions { get; } = "Writes the v4.0 log only: machine TrueBeam, serial number removed, couch axes kept, everything else in the header as it is.";
        public int ToConvert { get { return _all.Count(r => r.Include && r.CanConvert); } }
        public int SkippedCount { get { return _all.Count(r => !r.CanConvert); } }
        public string ConvertText { get { int n = ToConvert; return n == 1 ? "Convert 1 log" : "Convert " + n + " logs"; } }
        public string ShowSkippedText { get { return "Show the logs that won't be converted (" + SkippedCount + ")"; } }
        public bool InputIsDefault { get { return SamePath(InputFolder, _settings.InputFolder); } }
        public bool OutputIsDefault { get { return SamePath(OutputFolder, _settings.OutputFolder); } }

        CancellationTokenSource _searchCts;
        int _searchVersion;

        public MainViewModel()
        {
            string error;
            _settings = ConverterSettings.Load(out error);
            ApplySettings();
            Filter.Changed += (s, e) => Refresh();
            if (error != null) Message = error;
            else if (string.IsNullOrWhiteSpace(_settings.InputFolder) || string.IsNullOrWhiteSpace(_settings.OutputFolder))
                Message = "Set the default input and output folders in Settings (they are saved beside the app, in " + ConverterSettings.FileName + ").";
            Refresh();
        }

        void ApplySettings()
        {
            InputFolder = _settings.InputFolder ?? "";
            OutputFolder = _settings.OutputFolder ?? "";
            IncludeSubfolders = _settings.IncludeSubfolders;
            LeaveOutImaging = _settings.LeaveOutImaging;
            Overwrite = _settings.Overwrite;
            ShowSkipped = _settings.ShowSkipped;
            // the filter the window opens with (by default: today, 00:00 to 23:59)
            Filter.UseDateRange = _settings.UsePeriod;
            Filter.FromDate = _settings.PeriodStartDate(DateTime.Today);
            Filter.ToDate = DateTime.Today;
            Filter.FromTime = ConverterSettings.Time(_settings.PeriodFrom, TimeSpan.Zero);
            Filter.ToTime = ConverterSettings.Time(_settings.PeriodTo, new TimeSpan(23, 59, 0));
            Filter.UseTimeOfDay = _settings.UseTimeOfDay;
            Filter.DayFromTime = ConverterSettings.Time(_settings.DayFrom, new TimeSpan(8, 0, 0));
            Filter.DayToTime = ConverterSettings.Time(_settings.DayTo, new TimeSpan(17, 0, 0));
            OnPropertyChanged(nameof(InputIsDefault));
            OnPropertyChanged(nameof(OutputIsDefault));
        }

        static bool SamePath(string a, string b)
        {
            a = (a ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            b = (b ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        partial void OnFolderModeChanged(bool value) { Refresh(); }
        partial void OnInputFolderChanged(string value) { OnPropertyChanged(nameof(InputIsDefault)); Refresh(); }
        partial void OnIncludeSubfoldersChanged(bool value) { Refresh(); }
        partial void OnLeaveOutImagingChanged(bool value) { Refresh(); }

        /// <summary>"3 files chosen, from 2 folders" (or what to do when none are).</summary>
        public string ChosenFilesText
        {
            get
            {
                if (ChosenFiles.Count == 0) return "No files chosen yet.";
                if (ChosenFiles.Count == 1) return ChosenFiles[0];
                int folders = ChosenFiles.Select(f => Path.GetDirectoryName(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                return ChosenFiles.Count + " files chosen" + (folders == 1 ? ", in " + Path.GetDirectoryName(ChosenFiles[0]) : ", from " + folders + " folders");
            }
        }

        public bool HasChosenFiles { get { return ChosenFiles.Count > 0; } }

        /// <summary>Replaces (or, with <paramref name="add"/>, adds to) the chosen files and switches to them.</summary>
        public void ChooseFiles(IEnumerable<string> paths, bool add)
        {
            var list = (paths ?? Enumerable.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (list.Count == 0) return;
            if (!add) ChosenFiles.Clear();
            foreach (string p in list)
            {
                string full;
                try { full = Path.GetFullPath(p.Trim().Trim('"')); }
                catch (Exception ex) { AppLog.Warn("A chosen file was left out, its path isn't valid: " + p, ex); continue; }
                if (!ChosenFiles.Any(f => string.Equals(f, full, StringComparison.OrdinalIgnoreCase))) ChosenFiles.Add(full);
            }
            AppLog.Activity((add ? "Added files: " : "Chose files: ") + list.Count + ", now " + ChosenFiles.Count + " chosen");
            ChosenChanged();
            if (FolderMode) FolderMode = false;   // refreshes
            else Refresh();
        }

        void ChosenChanged()
        {
            OnPropertyChanged(nameof(ChosenFilesText));
            OnPropertyChanged(nameof(HasChosenFiles));
        }
        partial void OnOutputFolderChanged(string value) { OnPropertyChanged(nameof(OutputIsDefault)); Refresh(); }
        partial void OnOverwriteChanged(bool value) { Refresh(); }
        partial void OnShowSkippedChanged(bool value) { FillRows(); }

        // =========================================================================================
        // The list
        // =========================================================================================

        /// <summary>Finds and plans again (in the background; a newer request replaces an older one).</summary>
        async void Refresh()
        {
            if (IsBusy) return;
            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            int version = ++_searchVersion;
            ClearResult();
            string input = (InputFolder ?? "").Trim().Trim('"'), output = (OutputFolder ?? "").Trim().Trim('"');
            List<string> chosen = ChosenFiles.ToList();
            bool folderMode = FolderMode, subfolders = IncludeSubfolders, overwrite = Overwrite, includeImaging = !LeaveOutImaging;
            var settings = new FindSettings { FolderMode = true, Input = input, IncludeSubfolders = subfolders, Output = output };
            string error = folderMode ? Filter.ApplyTo(settings) : null;

            List<V4BatchItem> plan = null;
            string problem = null;
            var unreadable = new List<string>();   // subfolders that couldn't be searched
            if (error != null) problem = error;
            else if (output.Length == 0) problem = "Choose the output folder (the default is set in Settings).";
            else if (folderMode && input.Length == 0) problem = "Choose the input folder (the default is set in Settings).";
            else if (folderMode && !Directory.Exists(input)) problem = "The input folder was not found: " + input;
            else if (!folderMode && chosen.Count == 0) problem = "Choose the logs to convert (Choose files…; several can be selected).";
            else if (!folderMode && chosen.Any(f => !System.IO.File.Exists(f)))
            {
                List<string> missing = chosen.Where(f => !System.IO.File.Exists(f)).ToList();
                problem = (missing.Count == 1 ? "A chosen file was not found: " + missing[0]
                                              : missing.Count + " chosen files were not found, e.g. " + missing[0]) + " (choose the files again)";
            }
            AppLog.Debug("Listing the logs to convert", "Mode", folderMode ? "folder" : "chosen files", "Input", folderMode ? input : string.Join("; ", chosen),
                         "Include subfolders", subfolders, "Filter", folderMode && Filter.IsActive ? Filter.Describe() : "(none)", "Output folder", output,
                         "Replace", overwrite, "Leave out kV imaging", !includeImaging, "Problem", problem ?? "(none)");
            var listClock = System.Diagnostics.Stopwatch.StartNew();
            if (problem == null)
            {
                IsSearching = true;
                try
                {
                    plan = await Task.Run(() =>
                    {
                        if (!folderMode) return V4Batch.PlanFiles(chosen, output, overwrite);
                        List<LogFile> found = LogFinder.Find(settings, unreadable);
                        cts.Token.ThrowIfCancellationRequested();
                        return V4Batch.Plan(found, output, overwrite, includeImaging);
                    }, cts.Token);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    problem = ex.Message;
                    AppLog.Error("Finding the logs to convert failed: " + ex.Message, ex,
                                 "Mode", folderMode ? "folder" : "chosen files", "Input", folderMode ? input : string.Join("; ", chosen), "Include subfolders", subfolders, "Output folder", output);
                }
                finally { if (version == _searchVersion) IsSearching = false; }
            }
            if (version != _searchVersion) { AppLog.Debug("(that list was replaced by a newer one)"); return; }   // a newer search has started
            AppLog.Debug("Listed " + (plan?.Count ?? 0) + " log(s) in " + listClock.ElapsedMilliseconds + " ms");

            _all = (plan ?? new List<V4BatchItem>()).OrderBy(i => i.Date).Select(i => new LogRow(i)).ToList();
            foreach (LogRow r in _all) r.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(LogRow.Include)) { Counts(); if (!IsBusy) ClearResult(); } };
            FillRows();
            if (problem != null) ListSummary = problem;
            else if (_all.Count == 0) ListSummary = folderMode ? "No logs found" + (Filter.IsActive ? " for this filter." : ".") : "";
            else
            {
                int convert = _all.Count(r => r.CanConvert), already = _all.Count(r => r.Item.State == V4BatchState.AlreadyConverted),
                    v4 = _all.Count(r => r.Item.State == V4BatchState.NotV51), imaging = _all.Count(r => r.Item.State == V4BatchState.Imaging),
                    damaged = _all.Count(r => r.Item.State == V4BatchState.DamagedOutput),
                    other = _all.Count - convert - already - v4 - imaging;
                var parts = new List<string> { convert + (convert == 1 ? " log to convert" : " logs to convert") + (damaged > 0 ? " (" + damaged + " damaged, will redo)" : "") };
                if (already > 0) parts.Add(already + " already converted");
                if (v4 > 0) parts.Add(v4 + " already v4.0");
                if (imaging > 0) parts.Add(imaging + (imaging == 1 ? " CBCT log left out" : " CBCT logs left out"));

                if (other > 0) parts.Add(other + " that can't be converted");
                ListSummary = string.Join(" · ", parts) + (folderMode && Filter.IsActive ? "  (" + Filter.Describe() + ")" : "");
            }
            if (problem == null && unreadable.Count > 0)
                ListSummary += (ListSummary.Length > 0 ? " · " : "") + UnreadableText(unreadable);
            Counts();
        }

        /// <summary>"2 subfolders couldn't be searched (no access?): …"; their logs are not in the list.</summary>
        static string UnreadableText(List<string> unreadable)
        {
            return unreadable.Count + (unreadable.Count == 1 ? " subfolder" : " subfolders") + " couldn't be searched, so any logs in " +
                   (unreadable.Count == 1 ? "it are" : "them are") + " not listed (details in the log): " +
                   string.Join("; ", unreadable.Take(3).Select(u => u.Split(new[] { ": " }, 2, StringSplitOptions.None)[0])) +
                   (unreadable.Count > 3 ? "; …" : "");
        }

        void FillRows()
        {
            Rows.Clear();
            if (FailedOnly) { foreach (LogRow r in _all.Where(_failedRows.Contains)) Rows.Add(r); }
            else foreach (LogRow r in _all.Where(r => ShowSkipped || r.CanConvert || r.Outcome != RowOutcome.None)) Rows.Add(r);   // just converted: still listed
            OnPropertyChanged(nameof(ShowSkippedText));
        }

        void Counts()
        {
            OnPropertyChanged(nameof(ToConvert));
            OnPropertyChanged(nameof(SkippedCount));
            OnPropertyChanged(nameof(ConvertText));
            OnPropertyChanged(nameof(ShowSkippedText));
            ConvertCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand] void SelectAll() { foreach (LogRow r in _all.Where(r => r.CanConvert)) r.Include = true; }
        [RelayCommand] void SelectNone() { foreach (LogRow r in _all) r.Include = false; }
        [RelayCommand] void RefreshList() { Refresh(); }
        [RelayCommand] void ToggleListExpanded() { ListExpanded = !ListExpanded; }
        [RelayCommand] void CollapseList() { ListExpanded = false; }

        // =========================================================================================
        // Folders and files
        // =========================================================================================

        [RelayCommand]
        void BrowseInput()
        {
            string p = Dialogs.PickFolder("Folder with the v5.1 logs (this session; the default is in Settings)", InputFolder);
            if (p != null) InputFolder = p;
        }

        [RelayCommand]
        void BrowseOutput()
        {
            string p = Dialogs.PickFolder("Folder for the v4.0 logs (this session; the default is in Settings)", OutputFolder);
            if (p != null) OutputFolder = p;
        }

        [RelayCommand] void DefaultInput() { InputFolder = _settings.InputFolder ?? ""; }
        [RelayCommand] void DefaultOutput() { OutputFolder = _settings.OutputFolder ?? ""; }

        string ChooseFrom { get { return ChosenFiles.Count > 0 ? ChosenFiles[ChosenFiles.Count - 1] : InputFolder; } }

        /// <summary>Choose the logs to convert (several can be selected: Ctrl or Shift + click); replaces the files chosen before.</summary>
        [RelayCommand]
        void PickFiles()
        {
            ChooseFiles(Dialogs.OpenFiles("Logs to convert (select several with Ctrl or Shift + click)", Dialogs.BinFilter, ChooseFrom), add: false);
        }

        /// <summary>Add more logs to the chosen ones, e.g. from another folder.</summary>
        [RelayCommand]
        void AddFiles()
        {
            ChooseFiles(Dialogs.OpenFiles("Logs to add (select several with Ctrl or Shift + click)", Dialogs.BinFilter, ChooseFrom), add: true);
        }

        [RelayCommand]
        void ClearFiles()
        {
            if (ChosenFiles.Count == 0) return;
            ChosenFiles.Clear();
            ChosenChanged();
            Refresh();
        }

        [RelayCommand] void OpenOutput() { Dialogs.OpenFolder((OutputFolder ?? "").Trim().Trim('"')); }

        [RelayCommand]
        void ShowSettings()
        {
            var vm = new SettingsViewModel(_settings.Copy());
            if (Dialogs.ShowDialog(new SettingsWindow { DataContext = vm }) != true) return;
            _settings = vm.Settings;
            ApplySettings();
            Message = "";
            Refresh();
        }

        [RelayCommand] void DismissMessage() { Message = ""; }

        // =========================================================================================
        // Convert
        // =========================================================================================

        bool CanConvert() { return !IsBusy && ToConvert > 0; }

        [RelayCommand(CanExecute = nameof(CanConvert))]
        async Task Convert()
        {
            string output = (OutputFolder ?? "").Trim().Trim('"');
            try { Directory.CreateDirectory(output); }
            catch (Exception ex)
            {
                AppLog.Error("The output folder can't be used, nothing converted: " + ex.Message, ex, "Output folder", output);
                Dialogs.Warn("The output folder can't be used: " + ex.Message + "\n\nThe details are in the log: " + AppLog.FilePath);
                return;
            }

            var todo = _all.Where(r => r.Include && r.CanConvert).ToList();
            ClearResult();
            FromSummary = FolderMode ? (InputFolder ?? "").Trim().Trim('"') + (IncludeSubfolders ? " (with subfolders)" : "") + (Filter.IsActive ? " · " + Filter.Describe() : "")
                                     : ChosenFilesText;
            ToSummary = output;
            _batch = todo;
            _batchOutput = output;
            foreach (LogRow r in _all) { r.Outcome = RowOutcome.None; r.OnRetry = false; }
            bool overwrite = Overwrite;
            _batchOverwrite = overwrite;
            string from = FolderMode ? (InputFolder ?? "").Trim().Trim('"') + (IncludeSubfolders ? " (with subfolders)" : "") : (ChosenFiles.Count == 1 ? ChosenFiles[0] : ChosenFiles.Count + " chosen files");
            var notConverted = _all.Where(r => !(r.Include && r.CanConvert)).ToList();
            AppLog.Info("Convert " + todo.Count + (todo.Count == 1 ? " log" : " logs") + " to v4.0" +
                        Environment.NewLine + "from " + from + (FolderMode && Filter.IsActive ? ", " + Filter.Describe() : "") +
                        Environment.NewLine + "to " + output + (overwrite ? " (replacing logs already there)" : "") +
                        Environment.NewLine + FixedOptions +
                        (notConverted.Count > 0 ? Environment.NewLine + "Not converted: " + notConverted.Count + " (" +
                            string.Join(", ", notConverted.GroupBy(r => r.CanConvert ? "unticked" : r.Item.Reason).Select(g => g.Count() + " " + g.Key)) + ")" : ""));
            await RunBatch(todo, overwrite, retry: false);
        }

        bool CanRetry() { return !IsBusy && ShowRetry; }

        /// <summary>
        /// Converts the logs that failed in the last conversion again. The output folder is checked again
        /// first (V4Batch.Retry): a good file there now is skipped, a damaged one is redone as a new numbered file.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanRetry))]
        async Task RetryFailed()
        {
            var todo = _batch.Where(r => r.Failed).ToList();
            if (todo.Count == 0) return;
            AppLog.Info("Retry " + todo.Count + (todo.Count == 1 ? " failed log" : " failed logs"), todo.Select(r => "  " + r.Item.Path));
            await RunBatch(todo, _batchOverwrite, retry: true);
        }

        /// <summary>Converts one log that failed again (from its details under the row).</summary>
        [RelayCommand]
        async Task RetryRow(LogRow row)
        {
            if (row == null || !row.Failed || IsBusy) return;
            if (!_batch.Contains(row)) _batch.Add(row);
            AppLog.Info("Retry the failed log " + row.Item.Path);
            await RunBatch(new List<LogRow> { row }, _batchOverwrite, retry: true);
        }

        /// <summary>Copies a row's details (e.g. for an email to IT).</summary>
        [RelayCommand]
        void CopyDetail(LogRow row)
        {
            if (row == null || !row.HasDetail) return;
            try { Clipboard.SetText(row.File + ": " + row.Status + Environment.NewLine + row.Detail); }
            catch (Exception ex) { AppLog.Warn("Couldn't copy to the clipboard", ex); }
        }

        /// <summary>
        /// Converts <paramref name="todo"/> (of the current batch), showing progress, then the result for
        /// the whole batch. A retry checks the output folder again first (see RetryFailed).
        /// </summary>
        async Task RunBatch(List<LogRow> todo, bool overwrite, bool retry)
        {
            IsDone = false;
            if (FailedOnly) { FailedOnly = false; FillRows(); }
            _cancel = false;
            IsCancelling = false;
            _doneCount = 0;
            _totalCount = todo.Count;
            foreach (LogRow r in todo) { r.Status = "Waiting"; r.StatusKind = "neutral"; r.Detail = ""; r.Outcome = RowOutcome.None; }
            int ok = 0, failed = 0, skipped = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ShowRunning(null, ok, failed, skipped);
            IsBusy = true;
            ConvertCommand.NotifyCanExecuteChanged();
            RetryFailedCommand.NotifyCanExecuteChanged();
            var logLines = new List<string>();
            int cancelledAt = -1;
            for (int i = 0; i < todo.Count; i++)
            {
                if (_cancel) { cancelledAt = i; break; }   // between files: none is left half-written
                LogRow row = todo[i];
                row.Status = "Converting…";
                row.StatusKind = "running";
                row.IsCurrent = true;
                CurrentRowChanged?.Invoke(this, row);
                ShowRunning(row, ok, failed, skipped);
                var lines = new List<string>();
                V4BatchItem item = row.Item;
                ExportOutcome outcome;
                try { outcome = await Task.Run(() => retry ? V4Batch.Retry(item, overwrite, lines) : V4Batch.Convert(item, overwrite, lines)); }
                catch (Exception ex)
                {
                    outcome = ExportOutcome.Failed;
                    item.FailReason = FailureText.Short(ex);
                    item.Detail = ex.Message;
                    lines.Add("FAIL " + item.FileName + ": " + ex.Message);
                    AppLog.Error("Conversion of " + item.FileName + " failed: " + ex.Message, ex, "Log", item.Path, "Target", item.OutputPath);
                }
                switch (outcome)
                {
                    case ExportOutcome.Done:
                        row.Outcome = RowOutcome.Converted;
                        row.OnRetry = retry;
                        bool renamed = item.WrittenPath.Length > 0 && !LogFinder.PathEquals(item.WrittenPath, item.OutputPath);
                        if (item.Retried) { row.Status = "Converted (retried)"; row.StatusKind = "caution"; row.Detail = item.Detail; }
                        else
                        {
                            row.Status = retry ? "Converted (on retry)" : "Converted";
                            row.StatusKind = "ok";
                            if (renamed) row.Detail = "Written as " + Path.GetFileName(item.WrittenPath) + " (the earlier file is damaged and stays).";
                        }
                        ok++;
                        break;
                    case ExportOutcome.Skipped:
                        string why = lines.FirstOrDefault(l => l.StartsWith("SKIP", StringComparison.Ordinal)) ?? "";
                        int colon = why.IndexOf(": ", StringComparison.Ordinal);
                        row.Outcome = RowOutcome.Skipped;
                        row.Status = "Skipped" + (colon > 0 ? ": " + why.Substring(colon + 2) : "");
                        row.StatusKind = "neutral";
                        skipped++;
                        break;
                    default:
                        row.Outcome = RowOutcome.Failed;
                        row.Status = "Failed: " + (item.FailReason.Length > 0 ? item.FailReason : "see the app log");
                        row.StatusKind = "critical";
                        row.Detail = item.Detail;
                        failed++;
                        break;
                }
                row.IsCurrent = false;
                logLines.AddRange(lines.Count > 0 ? lines : new List<string> { row.Status + "  " + item.Path });
                _doneCount = i + 1;
                Progress = 100.0 * (i + 1) / todo.Count;
                ShowRunning(null, ok, failed, skipped);
            }
            if (cancelledAt >= 0)
                foreach (LogRow r in todo.Skip(cancelledAt)) { r.Status = "Not converted (cancelled)"; r.StatusKind = "caution"; r.Outcome = RowOutcome.Cancelled; }
            clock.Stop();

            Result = (retry ? "Retry: " : "") + (cancelledAt >= 0 ? "Cancelled: " + ok + " of " + todo.Count + " converted" : ok + " converted") +
                     (skipped > 0 ? ", " + skipped + " skipped" : "") + (failed > 0 ? ", " + failed + " failed" : "") + ".";
            AppLog.Info("Conversion finished: " + Result + " (" + Elapsed(clock.Elapsed) + ")", logLines);
            foreach (LogRow r in todo) r.Include = false;   // done; a later Convert won't repeat them (before IsDone: ticks clear the result)
            // the result is for the whole batch (a retry updates it)
            ShowFinished(cancelledAt >= 0, _batch.Count(r => r.Outcome == RowOutcome.Converted), _batch.Count(r => r.Failed),
                         _batch.Count(r => r.Outcome == RowOutcome.Skipped), _batch.Count, _batchOutput, clock.Elapsed);
            _failedRows = new HashSet<LogRow>(_batch.Where(r => r.Failed));
            int autoRetried = _batch.Count(r => r.Outcome == RowOutcome.Converted && r.Item.Retried);
            int onRetry = _batch.Count(r => r.Outcome == RowOutcome.Converted && r.OnRetry);
            PanelBadge = string.Join(" · ", new[] { autoRetried > 0 ? autoRetried + " retried" : null, onRetry > 0 ? onRetry + " on retry" : null }.Where(x => x != null));
            IsBusy = false;
            IsDone = true;
            ConvertCommand.NotifyCanExecuteChanged();
            RetryFailedCommand.NotifyCanExecuteChanged();
            Finished?.Invoke(this, EventArgs.Empty);
        }

        void ShowRunning(LogRow current, int ok, int failed, int skipped)
        {
            PanelKind = "running";
            PanelTitle = "Converting " + Math.Min(_doneCount + 1, _totalCount) + " of " + _totalCount + "…";
            PanelDetail = (IsCancelling ? "cancelling after this log · " : "") + Math.Round(100.0 * _doneCount / Math.Max(1, _totalCount)) + " % · " +
                          ok + " converted · " + failed + " failed" + (skipped > 0 ? " · " + skipped + " skipped" : "");
            PanelTooltip = current != null ? "Converting " + current.File : PanelTooltip;
            SetBar(ok + skipped, failed, _totalCount - _doneCount);
            OnPropertyChanged(nameof(Title));
        }

        void ShowFinished(bool cancelled, int ok, int failed, int skipped, int total, string output, TimeSpan took)
        {
            FailedCount = failed;

            string extra = (skipped > 0 ? ", " + skipped + " skipped" : "") + (failed > 0 ? ", " + failed + " failed" : "");
            if (cancelled)
            {
                PanelKind = "cancelled";
                PanelTitle = "Cancelled: " + ok + " of " + total + " converted" + extra;
            }
            else if (failed > 0)
            {
                PanelKind = "failed";
                PanelTitle = "Finished: " + ok + " converted" + extra;
            }
            else
            {
                PanelKind = "ok";
                PanelTitle = "Finished: " + (ok == 1 ? "1 log converted" : ok + " logs converted") + (skipped > 0 ? ", " + skipped + " skipped" : "");
            }
            PanelDetail = "in " + Elapsed(took) + (failed > 0 ? " · details in the log" : "");
            PanelTooltip = failed > 0 ? "Details in the log: " + AppLog.FilePath : "Written to " + output;
            SetBar(ok + skipped, failed, total - ok - skipped - failed);
        }

        void SetBar(int done, int failed, int left)
        {
            BarDone = new GridLength(Math.Max(0, done), GridUnitType.Star);
            BarFailed = new GridLength(Math.Max(0, failed), GridUnitType.Star);
            BarLeft = new GridLength(Math.Max(0, left), GridUnitType.Star);
        }

        static string Elapsed(TimeSpan t)
        {
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.ToString("mm\\:ss") : ((int)t.TotalMinutes) + ":" + t.ToString("ss");
        }

        /// <summary>Stop after the log being converted (it is finished, so no file is left half-written).</summary>
        [RelayCommand]
        void Cancel()
        {
            if (!IsBusy || _cancel) return;
            _cancel = true;
            IsCancelling = true;
            PanelDetail = "cancelling after this log · " + PanelDetail;
            AppLog.Activity("Conversion cancelled by the user");
        }

        /// <summary>The list shows only the logs that failed, or everything again.</summary>
        [RelayCommand]
        void ToggleFailedOnly()
        {
            FailedOnly = !FailedOnly;
            FillRows();
        }

        [RelayCommand] void DismissResult() { ClearResult(); }

        /// <summary>Hides the result panel (and the failed-only list): something has changed since.</summary>
        void ClearResult()
        {
            if (IsBusy) return;
            IsDone = false;
            Result = "";
            bool wasFiltered = FailedOnly;
            FailedOnly = false;
            FailedCount = 0;
            PanelBadge = "";
            _failedRows.Clear();
            if (wasFiltered) FillRows();
        }
    }
}
