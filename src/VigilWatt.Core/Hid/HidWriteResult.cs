namespace VigilWatt.Core.Hid;

/// <summary>一次主机写入的终态；只有 Completed 才能视为已发送。</summary>
public enum HidWriteOutcome
{
    NotAttempted,
    FailedBeforeSend,
    Completed,
    InFlightUnknown,
    Quarantined,
}

/// <summary>写终态与可选 Win32 错误码；调用方不得把未知终态当未发送重试。</summary>
public readonly record struct HidWriteResult(HidWriteOutcome Outcome, int Win32Error = 0)
{
    public bool Completed => Outcome == HidWriteOutcome.Completed;
}
