using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using ReskyGIWidget.Models;
using ReskyGIWidget.Services;

namespace ReskyGIWidget.ViewModels;

public sealed class ExpeditionItem : INotifyPropertyChanged
{
    private string _statusText = "";
    private string _timeText = "";
    private ImageSource? _avatar;

    public string AvatarUrl { get; init; } = "";

    public ImageSource? Avatar
    {
        get => _avatar;
        set
        {
            if (ReferenceEquals(_avatar, value)) return;
            _avatar = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText == value) return;
            _statusText = value;
            OnPropertyChanged();
        }
    }

    public string TimeText
    {
        get => _timeText;
        set
        {
            if (_timeText == value) return;
            _timeText = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class WidgetViewModel : INotifyPropertyChanged
{
    private enum TransformerStage
    {
        Static,
        Hourly,
        HalfHourly,
        Minute,
    }

    private DailyNote? _note;
    private DateTimeOffset _baseTime;
    private TransformerStage _transformerStage = TransformerStage.Static;
    private DateTimeOffset _transformerStageStart;
    private long _transformerStageBaseMinutes;
    private int _transformerHalfHourQueries;
    private bool _transformerZeroQueried;
    private bool _transformerRefreshRequested;

    private string _accountText = "未登录";
    private string _statusText = "";
    private string _resinText = "—";
    private double _resinProgress;
    private string _resinRecoveryText = "";
    private string _commissionsText = "—";
    private string _commissionExtraText = "";
    private string _weeklyText = "—";
    private string _expeditionTitleText = "—";
    private string _homeText = "—";
    private string _homeRecoveryText = "";
    private string _transformerText = "—";

    public ObservableCollection<ExpeditionItem> Expeditions { get; } = new();

    public string AccountText { get => _accountText; private set => SetField(ref _accountText, value); }
    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }
    public string ResinText { get => _resinText; private set => SetField(ref _resinText, value); }
    public double ResinProgress { get => _resinProgress; private set => SetField(ref _resinProgress, value); }
    public string ResinRecoveryText { get => _resinRecoveryText; private set => SetField(ref _resinRecoveryText, value); }
    public string CommissionsText { get => _commissionsText; private set => SetField(ref _commissionsText, value); }
    public string CommissionExtraText { get => _commissionExtraText; private set => SetField(ref _commissionExtraText, value); }
    public string WeeklyText { get => _weeklyText; private set => SetField(ref _weeklyText, value); }
    public string ExpeditionTitleText { get => _expeditionTitleText; private set => SetField(ref _expeditionTitleText, value); }
    public string HomeText { get => _homeText; private set => SetField(ref _homeText, value); }
    public string HomeRecoveryText { get => _homeRecoveryText; private set => SetField(ref _homeRecoveryText, value); }
    public string TransformerText { get => _transformerText; private set => SetField(ref _transformerText, value); }

    public void SetAccount(string account) => AccountText = account;
    public void SetStatus(string status) => StatusText = status;

    public void SetEmpty()
    {
        _note = null;
        ResetTransformerMechanism(null, DateTimeOffset.UtcNow);
        Expeditions.Clear();
        ResinText = "—";
        ResinProgress = 0;
        ResinRecoveryText = "";
        CommissionsText = "—";
        CommissionExtraText = "";
        WeeklyText = "—";
        ExpeditionTitleText = "—";
        HomeText = "—";
        HomeRecoveryText = "";
        TransformerText = "—";
    }

    public void SetData(DailyNote note)
    {
        _note = note;
        _baseTime = DateTimeOffset.UtcNow;
        ResetTransformerMechanism(note.Transformer, _baseTime);

        Expeditions.Clear();
        if (note.Expeditions is not null)
        {
            foreach (var expedition in note.Expeditions)
            {
                var item = new ExpeditionItem { AvatarUrl = expedition.AvatarSideIcon };
                Expeditions.Add(item);
                _ = LoadAvatarAsync(item);
            }
        }

        ResinText = $"{note.CurrentResin}/{note.MaxResin}";
        ResinProgress = note.MaxResin > 0
            ? Math.Clamp(note.CurrentResin * 100.0 / note.MaxResin, 0, 100)
            : 0;
        CommissionsText = $"{note.FinishedTaskNum}/{note.TotalTaskNum}";
        CommissionExtraText = note.IsExtraTaskRewardReceived ? "额外奖励已领取" : "额外奖励未领取";
        WeeklyText = $"{note.RemainResinDiscountNum}/{note.ResinDiscountNumLimit}";
        ExpeditionTitleText = $"{note.CurrentExpeditionNum}/{note.MaxExpeditionNum}";
        HomeText = $"{note.CurrentHomeCoin}/{note.MaxHomeCoin}";

        UpdateCountdowns(DateTimeOffset.UtcNow);
    }

    public void UpdateCountdowns(DateTimeOffset now)
    {
        if (_note is null) return;
        var elapsed = now - _baseTime;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        long resinRemain = Math.Max(0, (long)Math.Ceiling(ParseSeconds(_note.ResinRecoveryTime) - elapsed.TotalSeconds));
        ResinRecoveryText = resinRemain > 0 ? "回满还需 " + FormatHms(resinRemain) : "树脂已回满";
        if (_note.MaxResin > 0)
        {
            // 树脂每 8 分钟（480 秒）恢复 1 个：剩余时间每少 480 秒，数量 +1。
            int resin = _note.MaxResin;
            if (resinRemain > 0)
            {
                long unitsLeft = (resinRemain + 479) / 480;
                resin = (int)Math.Clamp(_note.MaxResin - unitsLeft, 0, _note.MaxResin);
            }
            ResinText = $"{resin}/{_note.MaxResin}";
            ResinProgress = Math.Clamp(resin * 100.0 / _note.MaxResin, 0, 100);
        }

        long homeRemain = Math.Max(0, (long)Math.Ceiling(ParseSeconds(_note.HomeCoinRecoveryTime) - elapsed.TotalSeconds));
        HomeRecoveryText = homeRemain > 0 ? "回满还需 " + FormatHms(homeRemain) : "洞天宝钱已满";
        if (_note.MaxHomeCoin > 0)
        {
            // 洞天宝钱每 1 小时恢复 30 个：剩余时间每少 3600 秒，数量 +30，始终保持 30 的倍数。
            int alignedMax = _note.MaxHomeCoin - _note.MaxHomeCoin % 30;
            int home = alignedMax;
            if (homeRemain > 0)
            {
                long unitsLeft = (homeRemain + 3599) / 3600;
                home = (int)Math.Clamp(alignedMax - unitsLeft * 30, 0, alignedMax);
            }
            HomeText = $"{home}/{_note.MaxHomeCoin}";
        }

        var expeditions = _note.Expeditions ?? new List<Expedition>();
        for (int i = 0; i < Expeditions.Count && i < expeditions.Count; i++)
        {
            var source = expeditions[i];
            bool finished = string.Equals(source.Status, "Finished", StringComparison.OrdinalIgnoreCase);
            long seconds = ParseSeconds(source.RemainedTime);
            if (finished || seconds <= 0)
            {
                Expeditions[i].StatusText = finished ? "已完成" : "探索中";
                Expeditions[i].TimeText = finished ? "" : "已完成";
            }
            else
            {
                long remain = Math.Max(1, (long)Math.Ceiling(seconds - elapsed.TotalSeconds));
                Expeditions[i].StatusText = "探索中";
                Expeditions[i].TimeText = FormatHms(remain);
            }
        }

        TransformerText = UpdateTransformer(_note.Transformer, now);
    }

    public bool ConsumeTransformerRefreshRequest()
    {
        if (!_transformerRefreshRequested) return false;
        _transformerRefreshRequested = false;
        return true;
    }

    private string UpdateTransformer(TransformerInfo? transformer, DateTimeOffset now)
    {
        if (transformer is null) return "—";
        if (!transformer.Obtained) return "未获得";
        var recovery = transformer.RecoveryTime;
        if (recovery is null) return "—";
        if (recovery.Reached) return "已就绪";

        switch (_transformerStage)
        {
            case TransformerStage.Hourly:
            {
                double elapsedHours = (now - _transformerStageStart).TotalHours;
                long hours = elapsedHours <= 0 ? 0 : (long)Math.Floor(elapsedHours);
                long current = _transformerStageBaseMinutes - hours * 60;
                if (current < 120)
                {
                    var transitionTime = _transformerStageStart.AddHours(hours);
                    EnterTransformerStage(current, transitionTime);
                    return UpdateTransformer(transformer, now);
                }
                return FormatMinutes(current);
            }
            case TransformerStage.HalfHourly:
            {
                if (_transformerHalfHourQueries < 2)
                {
                    double elapsedMinutes = (now - _transformerStageStart).TotalMinutes;
                    long dueMinutes = (_transformerHalfHourQueries + 1) * 30L;
                    if (elapsedMinutes >= dueMinutes)
                    {
                        _transformerHalfHourQueries++;
                        _transformerRefreshRequested = true;
                    }
                }
                return FormatMinutes(_transformerStageBaseMinutes);
            }
            case TransformerStage.Minute:
            {
                double elapsedMinutes = (now - _transformerStageStart).TotalMinutes;
                long minutes = elapsedMinutes <= 0 ? 0 : (long)Math.Floor(elapsedMinutes);
                long remain = _transformerStageBaseMinutes - minutes;
                if (remain <= 0)
                {
                    if (!_transformerZeroQueried)
                    {
                        _transformerZeroQueried = true;
                        _transformerRefreshRequested = true;
                    }
                    return "0分钟";
                }
                return FormatMinutes(remain);
            }
            default:
                return FormatMinutes(_transformerStageBaseMinutes);
        }
    }

    private void ResetTransformerMechanism(TransformerInfo? transformer, DateTimeOffset now)
    {
        _transformerRefreshRequested = false;
        _transformerHalfHourQueries = 0;
        _transformerZeroQueried = false;

        if (transformer is null || !transformer.Obtained || transformer.RecoveryTime is null ||
            transformer.RecoveryTime.Reached)
        {
            _transformerStage = TransformerStage.Static;
            _transformerStageStart = now;
            _transformerStageBaseMinutes = 0;
            return;
        }

        long initialMinutes = TotalMinutes(transformer.RecoveryTime);
        EnterTransformerStage(initialMinutes, now);
    }

    private void EnterTransformerStage(long baseMinutes, DateTimeOffset start)
    {
        _transformerStageBaseMinutes = Math.Max(0, baseMinutes);
        _transformerStageStart = start;
        _transformerHalfHourQueries = 0;
        _transformerZeroQueried = false;

        if (_transformerStageBaseMinutes >= 1440)
            _transformerStage = TransformerStage.Static;
        else if (_transformerStageBaseMinutes >= 120)
            _transformerStage = TransformerStage.Hourly;
        else if (_transformerStageBaseMinutes >= 60)
            _transformerStage = TransformerStage.HalfHourly;
        else
            _transformerStage = TransformerStage.Minute;
    }

    private static long TotalMinutes(RecoveryTimeInfo recovery)
        => (long)recovery.Day * 1440 + recovery.Hour * 60 + recovery.Minute;

    private static string FormatMinutes(long totalMinutes)
    {
        if (totalMinutes < 0) totalMinutes = 0;
        long days = totalMinutes / 1440;
        long hours = (totalMinutes % 1440) / 60;
        long minutes = totalMinutes % 60;
        var parts = new List<string>();
        if (days > 0) parts.Add($"{days}天");
        if (hours > 0) parts.Add($"{hours}小时");
        if (minutes > 0) parts.Add($"{minutes}分钟");
        return parts.Count > 0 ? string.Join("", parts) : "0分钟";
    }

    private static long ParseSeconds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        return long.TryParse(value.Trim(), out var seconds) ? Math.Max(0, seconds) : 0;
    }

    private static string FormatHms(long totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;
        return $"{hours:00}:{minutes:00}:{seconds:00}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static async Task LoadAvatarAsync(ExpeditionItem item)
    {
        if (string.IsNullOrWhiteSpace(item.AvatarUrl)) return;
        var image = await AvatarLoader.LoadAsync(item.AvatarUrl);
        if (image is not null) item.Avatar = image;
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
