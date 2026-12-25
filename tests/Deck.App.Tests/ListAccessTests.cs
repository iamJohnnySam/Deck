using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using Deck.App.Themes;

namespace Deck.App.Tests;

/// <summary>Reads a window the way a screen reader does, before and after its control styles are replaced.</summary>
public sealed class ListAccessTests
{
    [Fact]
    public void Buttons_in_a_list_can_still_be_reached_after_the_styles_change()
    {
        ExceptionDispatchInfo? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                var window = (Window)XamlReader.Parse("""
                    <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Left="-6000" Top="-6000" Width="300" Height="300"
                            ShowActivated="False" ShowInTaskbar="False" WindowStyle="None" Title="Deck list test">
                      <ScrollViewer><ItemsControl x:Name="List" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                        <ItemsControl.ItemTemplate><DataTemplate><Button Content="{Binding}" /></DataTemplate></ItemsControl.ItemTemplate>
                      </ItemsControl></ScrollViewer>
                    </Window>
                    """);
                ((ItemsControl)window.FindName("List")).ItemsSource = new[] { "One", "Two" };
                window.Resources.MergedDictionaries.Add(Styles());
                window.Show();
                Settle();
                Assert.Equal(["One", "Two"], Reachable(window));

                window.Resources.MergedDictionaries[0] = Styles();
                ListAccess.Refresh(window);
                Settle();
                Assert.Equal(["One", "Two"], Reachable(window));

                window.Hide();
                window.Resources.MergedDictionaries[0] = Styles();
                ListAccess.Refresh(window);
                Settle();
                window.Show();
                Settle();
                Assert.Equal(["One", "Two"], Reachable(window));
                window.Close();
            }
            catch (Exception e)
            {
                problem = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        problem?.Throw();
    }

    private static ResourceDictionary Styles() =>
        new() { Source = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml") };

    private static void Settle() => Wait(Task.Delay(300));

    private static string[] Reachable(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        return Wait(Task.Run(() => AutomationElement.FromHandle(handle)
            .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().Where(b => !b.Current.IsOffscreen).Select(b => b.Current.Name).Where(n => !n.StartsWith("Scroll", StringComparison.Ordinal)).ToArray()));
    }

    /// <summary>Keeps the window working while something else is waited for.</summary>
    private static T Wait<T>(Task<T> task)
    {
        Wait((Task)task);
        return task.GetAwaiter().GetResult();
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
    }
}
