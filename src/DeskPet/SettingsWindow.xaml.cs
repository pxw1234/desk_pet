using System.Windows;
using DeskPet.Services;

namespace DeskPet;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        var existing = SecretStore.Load();
        if (!string.IsNullOrWhiteSpace(existing))
            ApiKeyBox.Text = existing;
        var url = SecretStore.LoadBaseUrl();
        if (!string.IsNullOrWhiteSpace(url))
            BaseUrlBox.Text = url;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            MessageBox.Show("API Key 不能为空", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SecretStore.Save(key);
        var url = BaseUrlBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(url))
            SecretStore.SaveBaseUrl(url);
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
