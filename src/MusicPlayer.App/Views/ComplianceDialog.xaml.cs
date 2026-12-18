using System.Windows;
using MusicPlayer.Core;

namespace MusicPlayer.App.Views
{
    public partial class ComplianceDialog : Window
    {
        public ComplianceDialog(ComplianceFeature feature)
        {
            InitializeComponent();
            Feature = feature;
            TitleText.Text = ComplianceNotice.TitleFor(feature);
            DetailText.Text = ComplianceNotice.DetailFor(feature);
            StatementText.Text = ComplianceNotice.Statement;
        }

        public ComplianceFeature Feature { get; private set; }
        public bool Accepted { get; private set; }

        private void AckCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            AcceptButton.IsEnabled = AckCheckBox.IsChecked == true;
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            if (AckCheckBox.IsChecked != true) return;
            Accepted = true;
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Accepted = false;
            DialogResult = false;
            Close();
        }
    }
}
