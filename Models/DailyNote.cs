using System.Text.Json.Serialization;

namespace ReskyGIWidget.Models;

public sealed class DailyNote
{
    [JsonPropertyName("current_resin")] public int CurrentResin { get; set; }
    [JsonPropertyName("max_resin")] public int MaxResin { get; set; }
    [JsonPropertyName("resin_recovery_time")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string ResinRecoveryTime { get; set; } = "";

    [JsonPropertyName("finished_task_num")] public int FinishedTaskNum { get; set; }
    [JsonPropertyName("total_task_num")] public int TotalTaskNum { get; set; }
    [JsonPropertyName("is_extra_task_reward_received")] public bool IsExtraTaskRewardReceived { get; set; }

    [JsonPropertyName("remain_resin_discount_num")] public int RemainResinDiscountNum { get; set; }
    [JsonPropertyName("resin_discount_num_limit")] public int ResinDiscountNumLimit { get; set; }

    [JsonPropertyName("current_expedition_num")] public int CurrentExpeditionNum { get; set; }
    [JsonPropertyName("max_expedition_num")] public int MaxExpeditionNum { get; set; }
    [JsonPropertyName("expeditions")] public List<Expedition> Expeditions { get; set; } = new();

    [JsonPropertyName("current_home_coin")] public int CurrentHomeCoin { get; set; }
    [JsonPropertyName("max_home_coin")] public int MaxHomeCoin { get; set; }
    [JsonPropertyName("home_coin_recovery_time")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string HomeCoinRecoveryTime { get; set; } = "";

    [JsonPropertyName("transformer")] public TransformerInfo? Transformer { get; set; }
}

public sealed class Expedition
{
    [JsonPropertyName("avatar_side_icon")] public string AvatarSideIcon { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("remained_time")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string RemainedTime { get; set; } = "";
}

public sealed class TransformerInfo
{
    [JsonPropertyName("obtained")] public bool Obtained { get; set; }
    [JsonPropertyName("recovery_time")] public RecoveryTimeInfo? RecoveryTime { get; set; }
}

public sealed class RecoveryTimeInfo
{
    [JsonPropertyName("Day")] public int Day { get; set; }
    [JsonPropertyName("Hour")] public int Hour { get; set; }
    [JsonPropertyName("Minute")] public int Minute { get; set; }
    [JsonPropertyName("Second")] public int Second { get; set; }
    [JsonPropertyName("reached")] public bool Reached { get; set; }
}
