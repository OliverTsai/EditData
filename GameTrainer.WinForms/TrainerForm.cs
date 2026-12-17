using static GameTrainer.TestGameTargets;

namespace GameTrainer.WinForms;

internal sealed partial class TrainerForm : Form
{
    private readonly string testGamePath;
    private readonly System.Windows.Forms.Timer targetWatch = new() { Interval = 750 };
    private readonly List<string> feedback = [];
    private Target? selected;
    private TestGameScanSession? session;
    private bool changingList;
    private bool working;
    private bool closeRequested;
    private bool canClose;

    internal TrainerForm(string testGamePath)
    {
        this.testGamePath = testGamePath;
        BuildLayout();

        Shown += async (_, _) => await RunAsync(RefreshTargetsAsync);
        refresh.Click += async (_, _) => await RunAsync(RefreshTargetsAsync);
        targets.SelectedIndexChanged += async (_, _) =>
        {
            if (!changingList)
            {
                Target? requested = targets.SelectedItem as Target;
                await RunAsync(() => SelectTargetAsync(requested));
            }
        };

        firstScan.Click += async (_, _) => await RunCommandAsync("scan", searchValue.Text);
        nextScan.Click += async (_, _) => await RunCommandAsync("next", searchValue.Text);
        clear.Click += async (_, _) => await RunSessionAsync(active => active.Clear());
        locate.Click += async (_, _) => await RunCommandAsync("locate", "coins");
        prepare.Click += async (_, _) => await RunCommandAsync("set", newValue.Text);
        confirm.Click += async (_, _) => await RunCommandAsync("confirm");
        cancel.Click += async (_, _) => await RunCommandAsync("cancel");
        freeze.Click += async (_, _) => await RunCommandAsync("freeze", freezeValue.Text);
        stop.Click += async (_, _) => await RunCommandAsync("stop");

        targetWatch.Tick += async (_, _) =>
        {
            if (!working && selected is { } current && !IsCurrentTestGame(current, testGamePath))
            {
                await RunAsync(RefreshTargetsAsync);
            }
        };
        targetWatch.Start();
        FormClosing += OnClosing;
        FormClosed += (_, _) => targetWatch.Dispose();
        Render();
    }

    private Task RunCommandAsync(string command, string value = "") =>
        RunSessionAsync(active => active.Handle(command, value));

    private Task RunSessionAsync(Action<TestGameScanSession> action) => RunAsync(async () =>
    {
        if (selected is not { } current || session is not { } active)
        {
            return;
        }

        Target[] available = await Task.Run(() => GetTargets(testGamePath));
        if (!available.Contains(current))
        {
            await DropSelectionAsync();
            ShowTargets(available);
            status.Text = "原選取的 TestGame 已失效。請重新選取目標。";
            return;
        }

        feedback.Clear();
        await Task.Run(() => action(active));
        status.Text = string.Join("  ", feedback);
    });

    private async Task RefreshTargetsAsync()
    {
        Target[] available = await Task.Run(() => GetTargets(testGamePath));
        if (selected is { } current && !available.Contains(current))
        {
            await DropSelectionAsync();
            status.Text = "原選取的 TestGame 已失效。請重新選取目標。";
        }
        else if (selected is null)
        {
            status.Text = available.Length == 0
                ? "啟動本機 TestGame 後，按「重新整理」。"
                : "從左側清單選取一個 TestGame。";
        }
        ShowTargets(available);
    }

    private async Task SelectTargetAsync(Target? requested)
    {
        if (requested == selected)
        {
            return;
        }

        await DropSelectionAsync();
        Target[] available = await Task.Run(() => GetTargets(testGamePath));
        if (requested is not null && available.Contains(requested))
        {
            selected = requested;
            session = CreateSession(requested, testGamePath, message =>
            {
                if (!message.StartsWith("  ", StringComparison.Ordinal))
                {
                    feedback.Add(message);
                }
            });
            status.Text = $"已選取 PID {requested.ProcessId}。可以初搜或重新定位金幣。";
        }
        else
        {
            status.Text = "目標不可用。請重新整理後再選取。";
        }
        ShowTargets(available);
    }

    private async Task DropSelectionAsync()
    {
        TestGameScanSession? previous = session;
        session = null;
        selected = null;
        if (previous is not null)
        {
            await Task.Run(previous.StopFreeze);
        }
    }

    private void ShowTargets(Target[] available)
    {
        changingList = true;
        targets.BeginUpdate();
        try
        {
            targets.Items.Clear();
            targets.Items.AddRange(available);
            targets.SelectedItem = selected;
        }
        finally
        {
            targets.EndUpdate();
            changingList = false;
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (working || closeRequested)
        {
            return;
        }

        working = true;
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await DropSelectionAsync();
            ShowTargets([]);
            status.Text = "無法讀取本機 TestGame 的登記。請檢查建置目錄後重新整理。";
        }
        finally
        {
            working = false;
            Render();
            if (closeRequested)
            {
                await FinishClosingAsync();
            }
        }
    }

    private void Render()
    {
        var fields = session?.Candidates ?? [];
        candidates.BeginUpdate();
        try
        {
            candidates.Items.Clear();
            foreach (var field in fields)
            {
                candidates.Items.Add(new ListViewItem([field.Id, field.Name, field.Value.ToString()]));
            }
        }
        finally
        {
            candidates.EndUpdate();
        }
        count.Text = $"候選 {fields.Count} 筆";
        selectedTarget.Text = selected is { } target ? $"目前選取 PID {target.ProcessId}" : "目前未選取目標";
        confirmed.Text = session?.ConfirmedCoins is int coins ? $"已確認金幣 {coins}" : "金幣尚未確認";
        preview.Text = session?.PendingPreview is { } write
            ? $"待確認　金幣 {write.Expected} → {write.Desired}"
            : "無待確認修改";
        readback.Text = session?.Readback is int actual ? $"回讀 {actual}" : "回讀 —";
        lockState.Text = session?.FrozenValue is int locked ? $"已鎖定 {locked}" : "未鎖定";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool ready = !working && !closeRequested;
        bool hasTarget = ready && session is not null;
        refresh.Enabled = targets.Enabled = ready;
        searchValue.Enabled = firstScan.Enabled = clear.Enabled = locate.Enabled = hasTarget;
        nextScan.Enabled = hasTarget && session!.Candidates.Count > 0;
        newValue.Enabled = prepare.Enabled = hasTarget && session!.CanModify;
        confirm.Enabled = cancel.Enabled = hasTarget && session!.PendingPreview.HasValue;
        freezeValue.Enabled = freeze.Enabled = hasTarget && session!.CanFreeze;
        stop.Enabled = hasTarget && session!.FrozenValue.HasValue;
    }

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (canClose)
        {
            return;
        }
        e.Cancel = true;
        if (closeRequested)
        {
            return;
        }
        closeRequested = true;
        targetWatch.Stop();
        if (!working)
        {
            // Return from the current FormClosing event before closing again.
            await Task.Yield();
            await FinishClosingAsync();
        }
    }

    private async Task FinishClosingAsync()
    {
        await DropSelectionAsync();
        canClose = true;
        Close();
    }
}
