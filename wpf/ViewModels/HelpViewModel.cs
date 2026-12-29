using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.ViewModels
{
    public sealed class HelpViewModel : ViewModelBase
    {
        readonly Func<string, string> saveFilePrompt;
        HelpTopic selectedTopic;
        string exportStatus = "";

        public HelpViewModel(string initialTopicId = null, Func<string, string> saveFileDialogPrompt = null)
        {
            saveFilePrompt = saveFileDialogPrompt;
            Topics = new ObservableCollection<HelpTopic>(HelpTopicRegistry.CreateAll());
            CidrRows = CidrReference.BuildTable();
            PrivateRanges = CidrReference.BuildPrivateRanges();
            LastOctetBinaryRows = CidrReference.BuildLastOctetBinaryTable();

            ExportPdfCommand = new RelayCommand(ExecuteExportPdf, () => SelectedTopic != null);
            SelectedTopic = FindTopic(initialTopicId) ?? (Topics.Count > 0 ? Topics[0] : null);
        }

        public ObservableCollection<HelpTopic> Topics { get; private set; }
        public IList<CidrRow> CidrRows { get; private set; }
        public IList<PrivateRangeRow> PrivateRanges { get; private set; }
        public IList<LastOctetBinaryRow> LastOctetBinaryRows { get; private set; }

        public HelpTopic SelectedTopic
        {
            get { return selectedTopic; }
            set
            {
                if (SetProperty(ref selectedTopic, value))
                {
                    ExportStatus = "";
                    if (ExportPdfCommand != null) ExportPdfCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public string ExportStatus
        {
            get { return exportStatus; }
            private set { SetProperty(ref exportStatus, value); }
        }

        public RelayCommand ExportPdfCommand { get; private set; }

        public bool ExportSelectedTopicToFile(string filePath)
        {
            if (SelectedTopic == null || string.IsNullOrEmpty(filePath)) return false;
            byte[] bytes = SelectedTopic.BuildPdfBytes();
            File.WriteAllBytes(filePath, bytes);
            ExportStatus = "Saved PDF: " + Path.GetFileName(filePath);
            return true;
        }

        void ExecuteExportPdf()
        {
            if (SelectedTopic == null || saveFilePrompt == null) return;
            string dest = saveFilePrompt(SelectedTopic.SuggestedPdfName ?? "IPbind-Help.pdf");
            if (string.IsNullOrEmpty(dest)) return;
            try
            {
                ExportSelectedTopicToFile(dest);
            }
            catch (Exception ex)
            {
                ExportStatus = "Export failed: " + ex.Message;
            }
        }

        HelpTopic FindTopic(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (HelpTopic t in Topics)
                if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }
    }
}
