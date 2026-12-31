// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Расположение подписей зависит от доступной ширины меню.
/// </summary>
public enum NavigationLayout
{
    /// <summary>
    /// Только значки с подсказками.
    /// </summary>
    Icons,

    /// <summary>
    /// Подпись под значком.
    /// </summary>
    Stacked,

    /// <summary>
    /// Подпись справа от значка.
    /// </summary>
    Expanded
}

/// <summary>
/// Оболочка WPF отвечает за фокус, горячие клавиши и представление системного окна.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// Режим отображения кнопок навигации.
    /// </summary>
    public static readonly DependencyProperty MenuLayoutProperty =
        DependencyProperty.Register(nameof(MenuLayout), typeof(NavigationLayout), typeof(MainWindow),
            new PropertyMetadata(NavigationLayout.Expanded));

    /// <summary>
    /// Вариант меню для текущей ширины окна.
    /// </summary>
    public NavigationLayout MenuLayout
    {
        get => (NavigationLayout)GetValue(MenuLayoutProperty);
        private set => SetValue(MenuLayoutProperty, value);
    }

    /// <summary>
    /// Положение раздела в меню определяет направление перехода.
    /// </summary>
    private DesktopPage lastPage;

    /// <summary>
    /// Смещение текущей страницы не меняет расположение меню и заголовка.
    /// </summary>
    private readonly TranslateTransform pagePosition = new();

    /// <summary>
    /// Команды и данные активной сессии.
    /// </summary>
    private readonly MainViewModel model;

    /// <summary>
    /// Таймер обслуживания клиента продолжает работать при скрытом окне.
    /// </summary>
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>
    /// Значок создаётся только для рабочего экземпляра клиента.
    /// </summary>
    private NativeTray tray;

    /// <summary>
    /// Одновременно показывается только последнее актуальное предупреждение туннеля.
    /// </summary>
    private TrayNotice notice;

    /// <summary>
    /// Окно наблюдения за событиями существует только во время просмотра.
    /// </summary>
    private JournalWindow journalWindow;

    /// <summary>
    /// Обработчик сообщений значка.
    /// </summary>
    private HwndSource source;

    /// <summary>
    /// Сохранённое состояние перед F11.
    /// </summary>
    private WindowState? beforeFull;

    /// <summary>
    /// Границы обычного окна перед переходом на весь монитор.
    /// </summary>
    private WindowChrome chrome;

    /// <summary>
    /// Разрешение на закрытие после завершения сеанса.
    /// </summary>
    private bool exiting;

    /// <summary>
    /// Собрать представление без изменения сети и регистрации в Windows.
    /// </summary>
    /// <param name="viewModel">Сеанс приложения.</param>
    internal MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = model = viewModel;
        lastPage = model.Section;
        ContentArea.RenderTransform = pagePosition;
        WheelScroll.Attach(this);
        SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source.AddHook(TrayMessage);
        };
        model.PropertyChanged += ModelChanged;
        model.JournalRequested += PresentJournal;
        SizeChanged += Fit;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) Hide();
            Maximize.Tag = WindowState == WindowState.Maximized ? "Copy" : "Square";
        };
        Closing += OnClosing;
        Closed += OnClosed;
        PreviewKeyDown += OnKey;
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    /// <summary>
    /// Запустить интеграции Windows и обработчик повторного запуска.
    /// </summary>
    /// <param name="minimized">Остаться в трее без показа окна.</param>
    /// <param name="wake">Сигнал второго экземпляра.</param>
    internal void StartDesktop(bool minimized, EventWaitHandle wake)
    {
        model.Activate += Restore;
        model.ExitReady += ExitReady;
        model.Notification += Notify;
        model.UsageWarning += NotifyUsage;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(KeepVisible, DispatcherPriority.Loaded);
        tray = new NativeTray(handle, Program.Title);
        model.Start();
        tray.SetTitle("Relative Proxy · " + model.Status);
        timer.Tick += (_, _) =>
        {
            if (wake.WaitOne(0)) Restore();
            model.Tick(IsVisible);
        };
        timer.Start();
        if (!minimized) Show();
        Application.Current.SessionEnding += (_, _) => exiting = true;
    }

    /// <summary>
    /// Подстроить ширину меню и отступов, сохранив место под страницу при раскрытии меню.
    /// </summary>
    /// <param name="sender">Главное окно.</param>
    /// <param name="e">Предыдущий и новый размеры в логических единицах WPF.</param>
    private void Fit(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
        // При высоком DPI рабочая область может оказаться меньше минимального макета в 664 × 560.
        double scale = Math.Min(1, Math.Min(e.NewSize.Width / 664, e.NewSize.Height / 560));
        if (scale != Viewport.LayoutTransform.Value.M11)
            Viewport.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
        else if (!e.WidthChanged) return;

        double width = e.NewSize.Width / scale;
        const double pageWithMargins = 760;
        Rail.Width = Math.Clamp(width - pageWithMargins, 68, 208);
        MenuLayout = Rail.Width switch
        {
            < 116 => NavigationLayout.Icons,
            < 208 => NavigationLayout.Stacked,
            _ => NavigationLayout.Expanded
        };
        bool expanded = MenuLayout == NavigationLayout.Expanded;
        Navigation.Margin = expanded ? new Thickness(14, 0, 14, 12) : new Thickness(10, 0, 10, 12);
        BrandRow.HorizontalAlignment = GuardRow.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Brand.Visibility = GuardDetail.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Shortcut.Visibility = width < 986 ? Visibility.Collapsed : Visibility.Visible;
        CheckText.Visibility = width < 790 ? Visibility.Collapsed : Visibility.Visible;
        double inset = 14 + Math.Clamp((width - 720) / 5, 0, 14);
        TitleBar.Margin = new Thickness(inset, 0, 17, 0);
        ContentArea.Margin = new Thickness(inset, 0, inset - 14, 0);
    }

    /// <summary>
    /// Обновить подпись и плавно показать только новую страницу.
    /// </summary>
    /// <param name="sender">Модель.</param>
    /// <param name="e">Изменённое свойство.</param>
    private void ModelChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(model.Status))
        {
            notice?.Close();
            tray?.SetTitle("Relative Proxy · " + model.Status);
        }
        if (e.PropertyName != nameof(model.Page) || model.Section == lastPage) return;
        int direction = model.Section.CompareTo(lastPage);
        lastPage = model.Section;
        if (IsVisible) Transitions.Enter(ContentArea, pagePosition, Math.Sign(direction) * 12, 180, .67);
    }

    /// <summary>
    /// Повторный вызов восстанавливает окно с текущим выделением и фильтром.
    /// </summary>
    /// <param name="journal">События текущего запуска.</param>
    /// <param name="issue">Текст ошибки, если переход сделан из статуса.</param>
    private void PresentJournal(Journal journal, string issue)
    {
        if (journalWindow == null)
        {
            journalWindow = new JournalWindow(new JournalViewModel(journal))
            {
                Owner = this, ShowActivated = ShowActivated, Opacity = Opacity
            };
            journalWindow.Closed += (_, _) => journalWindow = null;
        }
        journalWindow.Present(issue);
    }

    /// <summary>
    /// Обработать команды вне текстовых полей редактора.
    /// </summary>
    /// <param name="sender">Окно.</param>
    /// <param name="e">Клавиша и модификаторы.</param>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (model.Saving) { e.Handled = true; return; }
        if (!e.IsRepeat && HandleKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    /// <summary>
    /// Оставить управление открытой панели и стандартному раскрытому списку.
    /// </summary>
    /// <param name="key">Нажатая клавиша.</param>
    /// <param name="modifiers">Модификаторы команды.</param>
    /// <returns>Команда обработана оболочкой.</returns>
    internal bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (model.Sheets.IsOpen)
        {
            if (key == Key.Escape && Keyboard.FocusedElement is not ComboBox { IsDropDownOpen: true } &&
                Keyboard.FocusedElement is not ComboBoxItem)
            {
                model.Sheets.Back();
                return true;
            }
            return false;
        }
        if (key == Key.F11 || key == Key.Escape && beforeFull != null) ToggleFullScreen();
        else if (modifiers != ModifierKeys.Control) return false;
        else if (key is >= Key.D1 and <= Key.D4) model.Navigate((DesktopPage)(key - Key.D1));
        else if (key == Key.F && model.Page is TrafficViewModel traffic) traffic.Find();
        else if (key == Key.K) model.VerifyCommand.Execute(null);
        else if (key == Key.L) model.LogsCommand.Execute(null);
        else return false;
        return true;
    }

    /// <summary>
    /// Перемещать окно за свободную область шапки.
    /// </summary>
    /// <param name="sender">Шапка.</param>
    /// <param name="e">Состояние мыши.</param>
    private void DragTitle(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ToggleMaximized(sender, e);
        else if (beforeFull == null && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    /// <summary>
    /// Переключить обычный и развёрнутый режим.
    /// </summary>
    /// <param name="sender">Кнопка или заголовок.</param>
    /// <param name="e">Событие ввода.</param>
    private void ToggleMaximized(object sender, RoutedEventArgs e)
    {
        if (beforeFull != null) ToggleFullScreen();
        else WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    /// <summary>
    /// Использовать полный экран текущего монитора с восстановлением прежнего размера.
    /// </summary>
    /// <param name="sender">Инициатор.</param>
    /// <param name="e">Команда F11 или кнопки.</param>
    private void ToggleFull(object sender, RoutedEventArgs e) => ToggleFullScreen();

    /// <summary>
    /// Сохранить исходный режим при переходе из развёрнутого окна.
    /// </summary>
    private void ToggleFullScreen()
    {
        if (beforeFull is WindowState previous)
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            WindowChrome.SetWindowChrome(this, chrome);
            beforeFull = null;
            WindowState = previous;
        }
        else
        {
            beforeFull = WindowState;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            chrome = WindowChrome.GetWindowChrome(this);
            WindowChrome.SetWindowChrome(this, null);
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// Свернуть без остановки туннеля.
    /// </summary>
    /// <param name="sender">Кнопка.</param>
    /// <param name="e">Действие пользователя.</param>
    private void HideWindow(object sender, RoutedEventArgs e) => Hide();

    /// <summary>
    /// Вернуться из трея или обработать повторный запуск.
    /// </summary>
    private void Restore()
    {
        notice?.Close();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        KeepVisible();
        Activate();
    }

    /// <summary>
    /// Учитывать смену масштаба и отключение внешнего монитора, пока клиент скрыт в трее.
    /// </summary>
    private void KeepVisible()
    {
        if (source == null || source.IsDisposed || WindowState != WindowState.Normal) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        MonitorArea.Fit(source.Handle, (width, height) =>
        {
            MinWidth = Math.Min(664, width / dpi.DpiScaleX);
            MinHeight = Math.Min(560, height / dpi.DpiScaleY);
        });
    }

    /// <summary>
    /// Предупредить о проблеме при скрытом клиенте либо о достижении порога трафика.
    /// </summary>
    /// <param name="title">Событие.</param>
    /// <param name="message">Публичное описание.</param>
    private void Notify(string title, string message)
    {
        if (tray == null || IsVisible) return;
        notice?.Close();
        notice = new TrayNotice(title, message, Restore);
        notice.Closed += (_, _) => notice = null;
        notice.Show();
    }

    /// <summary>
    /// Отдельный системный канал для предупреждений о расходе пакета.
    /// </summary>
    /// <param name="message">Название профиля и достигнутый порог.</param>
    private void NotifyUsage(string message) => tray?.Notify("Предупреждение о расходе", message);

    /// <summary>
    /// Маршрутизировать действия оболочки Windows.
    /// </summary>
    /// <param name="hwnd">Владелец.</param>
    /// <param name="msg">Код сообщения.</param>
    /// <param name="wParam">Идентификатор значка.</param>
    /// <param name="lParam">Событие оболочки.</param>
    /// <param name="handled">Признак обработки.</param>
    /// <returns>Ответ оконной процедуре.</returns>
    private IntPtr TrayMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0024 && beforeFull == null) // WM_GETMINMAXINFO
        {
            handled = MonitorArea.Maximize(hwnd, lParam);
            return IntPtr.Zero;
        }
        if (msg == NativeTray.TaskbarCreated) tray?.Register();
        if (msg == 0x007E) Dispatcher.InvokeAsync(KeepVisible, DispatcherPriority.Loaded); // WM_DISPLAYCHANGE
        if (msg != NativeTray.Callback) return IntPtr.Zero;
        handled = true;
        switch ((int)lParam)
        {
            case 0x203: // Двойной щелчок.
            case 0x405: // Щелчок по уведомлению.
                Restore();
                break;
            case 0x205: // Правая кнопка мыши.
                NativeTray.SetForegroundWindow(hwnd);
                CreateMenu().IsOpen = true;
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Построить меню управления туннелем и перехода к маршрутам.
    /// </summary>
    /// <returns>Меню с текущей командой сеанса.</returns>
    internal ContextMenu CreateMenu()
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint, Style = (Style)FindResource("TrayMenu"), Background = (Brush)FindResource("Panel"),
            Foreground = (Brush)FindResource("Text"), FontFamily = FontFamily, FontSize = 14
        };
        MenuItem Item(string title, Action run)
        {
            var item = new MenuItem { Header = title, Style = (Style)FindResource("TrayItem") };
            item.Click += (_, _) => run();
            return item;
        }
        menu.Items.Add(Item("Открыть Relative Proxy", Restore));
        var routes = Item("Настроить маршруты…", () => { Restore(); model.Navigate(DesktopPage.Routes); });
        routes.IsEnabled = model.Settings != null && model.Sheets.IsIdle && !model.Saving;
        menu.Items.Add(routes);
        var action = Item(model.ConnectionAction, () => model.ConnectCommand.Execute(null));
        action.IsEnabled = model.CanConnect && model.Sheets.IsIdle && !model.Saving;
        menu.Items.Add(action);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Выйти", () => { if (model.Sheets.IsOpen || model.Saving) Restore(); else model.ExitCommand.Execute(null); }));
        return menu;
    }

    /// <summary>
    /// Скрыть окно при Alt+F4, если клиент продолжает работать.
    /// </summary>
    /// <param name="sender">Окно.</param>
    /// <param name="e">Возможность отмены.</param>
    private void OnClosing(object sender, CancelEventArgs e)
    {
        if (exiting || tray == null) return;
        e.Cancel = true;
        Hide();
    }

    /// <summary>
    /// Завершить цикл сообщений после остановки сетевого процесса.
    /// </summary>
    private void ExitReady()
    {
        exiting = true;
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Отписать обработчики до освобождения хранилищ.
    /// </summary>
    /// <param name="sender">Окно.</param>
    /// <param name="e">Уведомление о закрытии.</param>
    private void OnClosed(object sender, EventArgs e)
    {
        timer.Stop();
        notice?.Close();
        tray?.Dispose();
        if (source is { IsDisposed: false }) source.RemoveHook(TrayMessage);
        model.Activate -= Restore;
        model.ExitReady -= ExitReady;
        model.Notification -= Notify;
        model.UsageWarning -= NotifyUsage;
        model.PropertyChanged -= ModelChanged;
        model.JournalRequested -= PresentJournal;
    }
}
