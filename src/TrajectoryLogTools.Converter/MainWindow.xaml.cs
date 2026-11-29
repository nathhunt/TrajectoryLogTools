using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace TrajectoryLogTools.Converter
{
    public partial class MainWindow : Window
    {
        public MainWindow() { InitializeComponent(); }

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
