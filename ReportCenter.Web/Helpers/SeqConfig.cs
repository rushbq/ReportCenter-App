namespace ReportCenter.Web.Helpers;

/// <summary>
/// Seq 設定的來源。統一寫法是 shared-infra 只放 <c>Serilog:ApiKey</c>（網址 <c>Serilog:SeqUrl</c> 預設在 appsettings.json），
/// 由程式自己 <c>WriteTo.Seq</c>。過渡期 shared-infra 可能還留著舊的 <c>Serilog:WriteTo</c>，那時照用、程式不另外加。
/// 做法同 PKPublicApi 的 <c>SeqConfig</c>。
/// </summary>
public enum SeqSource
{
    /// <summary>設定裡已有 Seq 的 <c>Serilog:WriteTo</c>（舊寫法），照用，程式不另外加（否則每筆寫兩次）。</summary>
    WriteTo,

    /// <summary>有 <c>Serilog:ApiKey</c> 與 <c>Serilog:SeqUrl</c>：程式自己加 Seq。</summary>
    ApiKey,

    /// <summary>都沒有：不寫 Seq。</summary>
    None,
}

public static class SeqConfig
{
    public static SeqSource GetSource(IConfiguration config)
    {
        var hasSeqWriteTo = config.GetSection("Serilog:WriteTo").GetChildren()
            .Any(sink => string.Equals(sink["Name"], "Seq", StringComparison.OrdinalIgnoreCase));
        if (hasSeqWriteTo)
            return SeqSource.WriteTo;

        return !string.IsNullOrWhiteSpace(config["Serilog:ApiKey"]) && !string.IsNullOrWhiteSpace(config["Serilog:SeqUrl"])
            ? SeqSource.ApiKey
            : SeqSource.None;
    }
}
