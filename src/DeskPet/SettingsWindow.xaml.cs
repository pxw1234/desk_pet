using System.Windows;
using DeskPet.Services;

namespace DeskPet;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ApiKeyBox.Text = SecretStore.LoadApiKey();
        BaseUrlBox.Text = SecretStore.LoadBaseUrl();
        ModelBox.Text = SecretStore.LoadModel();
        PromptBox.Text = SecretStore.LoadSystemPrompt();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            MessageBox.Show("API Key 不能为空", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SecretStore.SaveApiKey(key);
        SecretStore.SaveBaseUrl(BaseUrlBox.Text.Trim());
        SecretStore.SaveModel(ModelBox.Text.Trim());
        SecretStore.SaveSystemPrompt(PromptBox.Text.Trim());
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
