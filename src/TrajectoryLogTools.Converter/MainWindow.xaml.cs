using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TrajectoryLogTools.Converter
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                if (e.OldValue is MainViewModel old) { old.Finished -= OnFinished; old.CurrentRowChanged -= OnCurrentRow; }
                if (e.NewValue is MainViewModel vm) { vm.Finished += OnFinished; vm.CurrentRowChanged += OnCurrentRow; }
            };
        }

        // keep the log being converted in view
        void OnCurrentRow(object sender, LogRow row)
        {
            try { List.ScrollIntoView(row); }
            catch (Exception ex) { Core.AppLog.Warn("Couldn't scroll the list to the log being converted", ex); }
        }

        // finished: flash the taskbar button once if the window isn't in front
        void OnFinished(object sender, EventArgs e)
        {
            if (IsActive) return;
            try
            {
                var info = new FLASHWINFO
                {
                    cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                    hwnd = new WindowInteropHelper(this).Handle,
                    dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,   // until the window is brought to the front
                    uCount = 3,
                };
                FlashWindowEx(ref info);
            }
            catch (Exception ex) { Core.AppLog.Warn("Couldn't flash the taskbar button", ex); }
        }

        const uint FLASHW_ALL = 3, FLASHW_TIMERNOFG = 12;

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        // Logs dropped on the window are added to the chosen files (a folder dropped is the input folder).
        void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void Window_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!(DataContext is MainViewModel vm) || vm.IsBusy) return;
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] dropped) || dropped.Length == 0) return;
            try
            {
                string folder = dropped.FirstOrDefault(Directory.Exists);
                var files = dropped.Where(File.Exists).ToList();
                if (files.Count > 0) vm.ChooseFiles(files, add: !vm.FolderMode);
                else if (folder != null) { vm.InputFolder = folder; vm.FolderMode = true; }
            }
            catch (Exception ex)
            {
                Core.AppLog.Error("The dropped files could not be used: " + ex.Message, ex, "Dropped", string.Join("; ", dropped));
            }
        }
    }
}
