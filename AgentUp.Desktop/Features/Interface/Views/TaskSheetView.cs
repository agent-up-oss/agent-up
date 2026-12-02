using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.Services;
using AgentUp.Desktop.Shared.Providers;

namespace AgentUp.Desktop.Features.Interface.Views;

/// <summary>
/// One opened task from the Tasks board. An epic lists its tickets and the epic manager so a
/// person can jump to either, and every row also keeps the host URL.
/// </summary>
public sealed class TaskSheetView : UserControl
{
    public event Action? Closed;

    public event Action<string>? OpenTask;

    public event Action<string>? OpenMember;

    public event Action<Uri>? OpenUrl;

    public TaskSheetView()
    {
        AutomationProperties.SetAutomationId(this, DesktopAutomationIds.TaskSheet);
        Background = Brush("AgentUpColorCanvasBrush");
    }

    public void Show(CommandCenterTaskDetail detail)
    {
        var back = Button(
            DesktopAutomationIds.TaskSheetBack,
            detail.Epic is null ? "Back to the repository" : "Back to the epic",
            "‹",
            ["au-title-tool"]);
        back.Click += (_, _) => Closed?.Invoke();
        back.Width = 32;
        back.Height = 32;

        var heading = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                Text(detail.Title, ["au-heading"]),
                Text(detail.Meta, ["au-muted"]),
            },
        };

        var head = new Grid { ColumnDefinitions = Columns("Auto", "*"), ColumnSpacing = 10 };
        Grid.SetColumn(heading, 1);
        head.Children.Add(back);
        head.Children.Add(heading);

        var body = new StackPanel { Spacing = 16 };
        if (Uri.TryCreate(detail.Url, UriKind.Absolute, out var host))
            body.Children.Add(HostRow(DesktopAutomationIds.TaskSheetHost, host, "Open on the host", host.ToString()));
        if (detail.Epic is { } epic)
            body.Children.Add(EpicChip(epic));
        if (detail.Kind == "epic")
            body.Children.Add(Managers(detail.Managers));

        if (!string.IsNullOrWhiteSpace(detail.Markdown))
            body.Children.Add(Description(detail.Markdown));

        if (detail.Kind == "epic")
            body.Children.Add(Tickets(detail.Tickets));

        var column = new StackPanel
        {
            Spacing = 16,
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { head, body },
        };

        Content = new ScrollViewer
        {
            Padding = new Thickness(24, 16, 24, 40),
            Content = column,
        };
    }

    private Control EpicChip(CommandCenterEpicLink epic)
    {
        var button = QuietButton(
            DesktopAutomationIds.TaskSheetEpic,
            $"Open epic #{epic.Number}",
            Row(
                Text("Epic", ["au-field-label"]),
                Text($"#{epic.Number} · {epic.Title}", ["au-workspace-name"])));
        button.Click += (_, _) => OpenTask?.Invoke(epic.Id);
        return button;
    }

    private Control Managers(IReadOnlyList<CommandCenterEpicManagerLink> managers)
    {
        var block = new StackPanel { Spacing = 8 };
        block.Children.Add(Text(
            managers.Count <= 1 ? "Epic manager" : $"Epic managers · {managers.Count}",
            ["au-field-label"]));
        if (managers.Count == 0)
        {
            block.Children.Add(Text("No epic manager on this team.", ["au-muted"]));
            return block;
        }

        foreach (var manager in managers)
        {
            var button = QuietButton(
                DesktopAutomationIds.TaskSheetManager(manager.WorkspaceId),
                $"Open {manager.DisplayName}",
                Row(Avatar(manager.Initials), Text(manager.DisplayName, ["au-workspace-name"])));
            var workspaceId = manager.WorkspaceId;
            button.Click += (_, _) => OpenMember?.Invoke(workspaceId);
            block.Children.Add(button);
        }

        return block;
    }

    private Control Tickets(IReadOnlyList<CommandCenterEpicTicketLink> tickets)
    {
        var open = tickets.Count(ticket => ticket.State == "open");
        var block = new StackPanel { Spacing = 8 };
        block.Children.Add(Text($"Tickets · {open} open / {tickets.Count - open} closed", ["au-field-label"]));
        if (tickets.Count == 0)
        {
            block.Children.Add(Text("No tickets on this epic yet.", ["au-muted"]));
            return block;
        }

        foreach (var ticket in tickets)
        {
            var id = ticket.Id;
            var standing = ticket.State == "closed"
                ? "Closed"
                : string.Join(" · ", new[] { "Open", ticket.AssigneeLogin }.Where(part => part is { Length: > 0 }));
            var openInApp = QuietButton(
                DesktopAutomationIds.TaskSheetTicket(id),
                $"Open ticket #{ticket.Number}",
                Row(
                    ticket.AssigneeLogin is { Length: > 0 }
                        ? Avatar(TaskSourceMember.InitialsFrom(ticket.AssigneeLogin))
                        : new Border { Width = 24, Height = 24 },
                    Column($"#{ticket.Number} · {ticket.Title}", standing)));
            openInApp.HorizontalAlignment = HorizontalAlignment.Stretch;
            openInApp.Click += (_, _) => OpenTask?.Invoke(id);

            var row = new Grid { ColumnDefinitions = Columns("*", "Auto"), ColumnSpacing = 10 };
            Grid.SetColumn(openInApp, 0);
            row.Children.Add(openInApp);
            if (Uri.TryCreate(ticket.Url, UriKind.Absolute, out var host))
            {
                var onHost = HostLink(
                    DesktopAutomationIds.TaskSheetTicketHost(id),
                    host,
                    $"Open ticket #{ticket.Number} on the host");
                Grid.SetColumn(onHost, 1);
                row.Children.Add(onHost);
            }

            block.Children.Add(row);
        }

        return block;
    }

    private static Control Description(string markdown)
    {
        var panel = new StackPanel { Spacing = 8 };
        AutomationProperties.SetAutomationId(panel, DesktopAutomationIds.TaskSheetDescription);
        foreach (var block in TaskSheetMarkdown.Parse(markdown))
        {
            panel.Children.Add(block.Kind switch
            {
                "heading" => Text(block.Text, block.Level <= 2 ? ["au-md-heading"] : ["au-md-heading", "au-md-heading--minor"]),
                "list" => ListItem(block.Text),
                _ => Text(block.Text, ["au-md-paragraph"]),
            });
        }

        return panel;
    }

    private static Control ListItem(string text)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        row.Children.Add(Text("•", ["au-md-marker"]));
        row.Children.Add(Text(text, ["au-md-paragraph"]));
        return row;
    }

    private Control HostRow(string automationId, Uri url, string label, string text)
    {
        var button = QuietButton(automationId, label, Text(text, ["au-muted"]));
        button.Click += (_, _) => OpenUrl?.Invoke(url);
        return button;
    }

    private Button HostLink(string automationId, Uri url, string label)
    {
        var button = Button(automationId, label, "On host", ["au-muted"]);
        button.Click += (_, _) => OpenUrl?.Invoke(url);
        return button;
    }

    private static Border Quiet(Control child)
    {
        var border = new Border
        {
            Child = child,
            Padding = new Thickness(14, 12),
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("AgentUpColorBorderSubtleBrush"),
            Background = Brush("AgentUpColorCanvasBrush"),
            ClipToBounds = true,
        };
        border.Classes.Add("au-quiet");
        return border;
    }

    private static Button QuietButton(string automationId, string label, Control content)
    {
        var button = Button(automationId, label, "", []);
        button.Content = Quiet(content);
        button.Padding = new Thickness(0);
        button.Background = Brushes.Transparent;
        button.BorderThickness = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private static Button Button(string automationId, string label, string text, string[] classes)
    {
        var button = new Button
        {
            Content = text.Length == 0 ? null : Text(text, classes),
            ClickMode = ClickMode.Press,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        foreach (var name in classes)
            button.Classes.Add(name);
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        return button;
    }

    private static Control Row(params Control[] children)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var child in children)
            row.Children.Add(child);
        return row;
    }

    private static Control Column(string title, string meta)
    {
        return new StackPanel
        {
            Spacing = 2,
            Children =
            {
                Text(title, ["au-workspace-name"]),
                Text(meta, ["au-muted"]),
            },
        };
    }

    private static Control Avatar(string initials)
    {
        return new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = Brush("AgentUpColorAvatar0Brush"),
            Child = new TextBlock
            {
                Text = initials.Length == 0 ? "?" : initials,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("AgentUpColorOnAvatarBrush") ?? Brushes.White,
            },
        };
    }

    private static TextBlock Text(string value, string[] classes)
    {
        var text = new TextBlock
        {
            Text = value,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        foreach (var name in classes)
            text.Classes.Add(name);
        return text;
    }

    private static ColumnDefinitions Columns(params string[] widths)
        => new(string.Join(",", widths));

    private static IBrush? Brush(string key)
        => Application.Current is { } application
           && application.TryFindResource(key, application.ActualThemeVariant, out var value)
            ? value as IBrush
            : null;
}
