using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using TL;
using WTelegram;
using static MessageWipe.UiText;

namespace MessageWipe;

internal static class UiText
{
    internal static string Localize(string russian, string english)
    {
#if ENGLISH_UI
        return english;
#else
        return russian;
#endif
    }
}

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => AppBuilder.Configure<App>()
        .UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class MainWindow : Window
{
    private readonly TextBox apiId = new() { Watermark = "API ID" };
    private readonly TextBox apiHash = new() { Watermark = "API hash", PasswordChar = '●' };
    private readonly TextBox phone = new() { Watermark = Localize("Номер телефона с кодом страны", "Phone number with country code") };
    private readonly Button connect = new() { Content = Localize("Войти", "Sign in") };
    private readonly Button wipe = new() { Content = Localize("Удалить в выбранных чатах", "Delete in selected chats"), IsEnabled = false };
    private readonly Button stop = new() { Content = Localize("Остановить", "Stop"), IsEnabled = false };
    private readonly CheckBox includeOthers = new() { Content = Localize("Удалять чужие сообщения при наличии прав", "Delete other people's messages when permitted") };
    private readonly TextBlock status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly StackPanel chats = new() { Spacing = 4 };
    private readonly List<(DialogTarget Target, CheckBox Box)> targets = [];
    private Client? client;
    private CancellationTokenSource? operation;
    private bool busy;

    public MainWindow()
    {
        Title = "MessageWipe — Telegram";
        Width = 680;
        Height = 640;
        MinWidth = 370;
        MinHeight = 430;
        var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,*,Auto") };
        var login = new StackPanel { Spacing = 6, Children =
        {
            new TextBlock { Text = Localize("Получите API ID и API hash на my.telegram.org → API development tools.", "Get your API ID and API hash at my.telegram.org → API development tools."),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            apiId, apiHash, phone, connect
        } };
        var scroll = new ScrollViewer { Content = chats, Margin = new Thickness(0, 12) };
        var footer = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = Localize("Личные чаты: история у обеих сторон. Группы: по умолчанию только ваши сообщения.",
                                "Private chats: history for both sides. Groups: only your own messages by default."),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            includeOthers, new WrapPanel { Children = { wipe, stop } }, status
        } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        layout.Children.Add(login);
        layout.Children.Add(scroll);
        layout.Children.Add(footer);
        Content = layout;
        connect.Click += async (_, _) => await ConnectAsync();
        wipe.Click += async (_, _) => await WipeAsync();
        stop.Click += (_, _) => { operation?.Cancel(); stop.IsEnabled = false; };
        Closing += (_, e) =>
        {
            if (!busy) return;
            e.Cancel = true;
            operation?.Cancel();
            status.Text = Localize("Дождитесь завершения текущего запроса, затем закройте окно.", "Wait for the current request to finish, then close the window.");
        };
        Closed += (_, _) => client?.Dispose();
    }

    private async Task ConnectAsync()
    {
        if (!int.TryParse(apiId.Text, out var id) || id <= 0 || string.IsNullOrWhiteSpace(apiHash.Text)
            || string.IsNullOrWhiteSpace(phone.Text))
        {
            status.Text = Localize("Заполните API ID, API hash и номер телефона.", "Enter your API ID, API hash, and phone number.");
            return;
        }

        busy = true;
        connect.IsEnabled = false;
        status.Text = Localize("Подключение…", "Connecting…");
        try
        {
            var hash = apiHash.Text.Trim();
            var number = phone.Text.Trim();
            var sessionKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{id}:{number}")));
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessageWipe");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var session = Path.Combine(directory, sessionKey + ".session");
            WTelegram.Helpers.Log = (_, _) => { };
            client = new Client(key => key switch
            {
                "api_id" => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "api_hash" => hash,
                "phone_number" => number,
                "session_pathname" => session,
                _ => null
            });

            var input = number;
            while (await client.Login(input) is { } step)
            {
                var prompt = step switch
                {
                    "verification_code" => Localize("Введите код входа от Telegram", "Enter the sign-in code from Telegram"),
                    "password" => Localize("Введите пароль двухэтапной проверки", "Enter your two-step verification password"),
                    "email" => Localize("Введите адрес электронной почты для входа", "Enter your sign-in email address"),
                    "email_verification_code" => Localize("Введите код из письма Telegram", "Enter the code from Telegram's email"),
                    _ => throw new InvalidOperationException(Localize($"Этот шаг входа не поддерживается: {step}", $"Unsupported sign-in step: {step}"))
                };
                var accepted = await AskAsync(Localize("Вход в Telegram", "Sign in to Telegram"), prompt, Localize("Продолжить", "Continue"), true);
                if (string.IsNullOrWhiteSpace(accepted)) throw new OperationCanceledException();
                input = step == "password" ? accepted : accepted.Trim();
            }

            status.Text = Localize("Загружаю чаты…", "Loading chats…");
            var dialogs = await client.Messages_GetAllDialogs();
            foreach (var dialog in dialogs.dialogs.OfType<Dialog>())
            {
                DialogTarget? target = dialog.peer switch
                {
                    PeerUser p when dialogs.users.GetValueOrDefault(p.user_id) is { } user =>
                        new(Localize($"{user} · личный чат", $"{user} · private chat"), user, null, true),
                    PeerChat p when dialogs.chats.GetValueOrDefault(p.chat_id) is Chat { migrated_to: null } group =>
                        new(Localize($"{group.Title} · группа", $"{group.Title} · group"), group, null, false, group.flags.HasFlag(Chat.Flags.creator)
                                                    || group.admin_rights?.flags.HasFlag(ChatAdminRights.Flags.delete_messages) == true),
                    PeerChannel p when dialogs.chats.GetValueOrDefault(p.channel_id) is Channel channel
                        && channel.flags.HasFlag(Channel.Flags.megagroup) =>
                        new(Localize($"{channel.Title} · группа", $"{channel.Title} · group"), channel, channel, false, channel.flags.HasFlag(Channel.Flags.creator)
                                                    || channel.admin_rights?.flags.HasFlag(ChatAdminRights.Flags.delete_messages) == true),
                    _ => null
                };
                if (target is null) continue;
                var box = new CheckBox { Content = target.Name };
                box.IsCheckedChanged += (_, _) => UpdateWipeButton();
                targets.Add((target, box));
                chats.Children.Add(box);
            }
            apiId.IsEnabled = apiHash.IsEnabled = phone.IsEnabled = false;
            apiHash.Clear();
            status.Text = targets.Count == 0 ? Localize("Поддерживаемых чатов не найдено.", "No supported chats found.")
                            : Localize("Отметьте чаты для удаления.", "Select the chats you want to clear.");
        }
        catch (Exception ex)
        {
            client?.Dispose();
            client = null;
            chats.Children.Clear();
            targets.Clear();
            connect.IsEnabled = true;
            status.Text = ex is OperationCanceledException ? Localize("Вход отменён.", "Sign-in canceled.")
                            : Localize($"Не удалось войти или загрузить чаты: {ex.Message}", $"Could not sign in or load chats: {ex.Message}");
        }
        finally { busy = false; UpdateWipeButton(); }
    }

    private async Task WipeAsync()
    {
        if (busy || client is not { } account) return;
        var selected = targets.Where(x => x.Box.IsChecked == true).Select(x => x.Target).ToArray();
        if (selected.Length == 0) return;
        var moderate = includeOthers.IsChecked == true;
        var moderationCount = moderate ? selected.Count(x => x.CanModerate) : 0;
        busy = true;
        UpdateWipeButton();
        try
        {
            if (await AskAsync(Localize("Подтвердите удаление", "Confirm deletion"),
                Localize($"Выбрано чатов: {selected.Length}.", $"Selected chats: {selected.Length}.")
                + "\n" + string.Join("\n", selected.Take(8).Select(x => x.Name))
                + (selected.Length > 8 ? Localize($"\n… и ещё {selected.Length - 8}", $"\n… and {selected.Length - 8} more") : "")
                + Localize("\n\nВ личных чатах история будет удалена у обеих сторон.",
                    "\n\nIn private chats, history will be deleted for both sides.")
                + (moderationCount > 0
                    ? Localize($" В группах с правом модерации ({moderationCount}) будут удалены и чужие сообщения, в остальных — только ваши.",
                        $" Other people's messages will also be deleted in groups where you have permission ({moderationCount}); elsewhere in groups, only your own messages will be deleted.")
                    : Localize(" В группах будут удалены только ваши сообщения.", " In groups, only your own messages will be deleted."))
                + Localize(" Отменить удаление нельзя.", " This cannot be undone."),
                Localize("Удалить безвозвратно", "Delete permanently")) is null) return;

            using var cancellation = new CancellationTokenSource();
            operation = cancellation;
            stop.IsEnabled = true;
            chats.IsEnabled = includeOthers.IsEnabled = false;
            var completed = 0;
            try
            {
                foreach (var target in selected)
                {
                    status.Text = Localize($"Обработано: {completed}/{selected.Length}. Сейчас: {target.Name}",
                                            $"Processed: {completed}/{selected.Length}. Current chat: {target.Name}");
                    await target.DeleteAsync(account, moderate, cancellation.Token);
                    completed++;
                }
                status.Text = Localize($"Готово. Обработано чатов: {completed}/{selected.Length}.", $"Done. Chats processed: {completed}/{selected.Length}.");
            }
            catch (OperationCanceledException)
            {
                status.Text = Localize($"Остановлено. Обработано чатов: {completed}/{selected.Length}. Текущий чат мог быть очищен частично.",
                                    $"Stopped. Chats processed: {completed}/{selected.Length}. The current chat may have been partially cleared.");
            }
            catch (Exception ex)
            {
                status.Text = Localize($"Удаление остановлено после {completed}/{selected.Length} чатов. Текущий чат мог быть очищен частично: {ex.Message}",
                                    $"Deletion stopped after {completed}/{selected.Length} chats. The current chat may have been partially cleared: {ex.Message}");
            }
        }
        finally
        {
            operation = null;
            stop.IsEnabled = false;
            chats.IsEnabled = includeOthers.IsEnabled = true;
            busy = false;
            UpdateWipeButton();
        }
    }

    private void UpdateWipeButton() => wipe.IsEnabled = !busy && targets.Any(x => x.Box.IsChecked == true);

    private Task<string?> AskAsync(string title, string message, string action, bool secret = false)
    {
        var input = new TextBox { PasswordChar = '●' };
        var dialog = new Window { Title = title, Width = 430, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var confirm = new Button { Content = action, IsDefault = secret };
        var cancel = new Button { Content = Localize("Отмена", "Cancel"), IsCancel = true };
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        if (secret) body.Children.Add(input);
        body.Children.Add(new WrapPanel { Children = { cancel, confirm } });
        dialog.Content = body;
        confirm.Click += (_, _) => dialog.Close(secret ? input.Text : string.Empty);
        cancel.Click += (_, _) => dialog.Close(null);
        return dialog.ShowDialog<string?>(this);
    }
}
