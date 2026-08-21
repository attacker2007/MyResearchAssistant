using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyResearchAssistant;

public sealed partial class MainWindow : Window
{
    public new static MainWindow? Current { get; private set; }

    public MainWindow()
    {
        Current = this;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");

        // Navigate the root frame to the main page on startup.
        NavView.SelectedItem = NavView.MenuItems[0];
        RootFrame.Navigate(typeof(Views.LibraryPage));
    }

    public void Navigate(Type pageType, object? parameter = null)
    {
        RootFrame.Navigate(pageType, parameter);
        
        if (pageType == typeof(Views.LibraryPage))
            NavView.SelectedItem = NavView.MenuItems[0];
        else if (pageType == typeof(Views.ProjectsPage))
            NavView.SelectedItem = NavView.MenuItems[1];
        else if (pageType == typeof(Views.ChatPage))
            NavView.SelectedItem = NavView.MenuItems[2];
        else if (pageType == typeof(Views.SettingsPage))
            NavView.SelectedItem = NavView.SettingsItem;
    }

    public void SetNavPaneVisible(bool visible)
    {
        NavView.IsPaneVisible = visible;
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
        {
            RootFrame.Navigate(typeof(Views.SettingsPage));
        }
        else if (args.InvokedItemContainer != null)
        {
            var navItemTag = args.InvokedItemContainer.Tag?.ToString();
            switch (navItemTag)
            {
                case "LibraryPage":
                    RootFrame.Navigate(typeof(Views.LibraryPage));
                    break;
                case "ProjectsPage":
                    RootFrame.Navigate(typeof(Views.ProjectsPage));
                    break;
                case "ChatPage":
                    RootFrame.Navigate(typeof(Views.ChatPage));
                    break;
                case "SettingsPage":
                    RootFrame.Navigate(typeof(Views.SettingsPage));
                    break;
            }
        }
    }
}
