using Microsoft.Extensions.Configuration;
using ReportCenter.Web.Helpers;

namespace ReportCenter.Tests;

public class SeqConfigTests
{
    private static IConfiguration Build(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void 內部站寫法_有WriteTo的Seq就照用()
    {
        var config = Build(("Serilog:WriteTo:0:Name", "Seq"), ("Serilog:WriteTo:0:Args:serverUrl", "http://seq"));
        Assert.Equal(SeqSource.WriteTo, SeqConfig.GetSource(config));
    }

    [Fact]
    public void 測試機共用檔_WriteTo和ApiKey都有時不重複加()
    {
        var config = Build(("Serilog:WriteTo:0:Name", "seq"), ("Serilog:ApiKey", "k"), ("Serilog:SeqUrl", "http://seq"));
        Assert.Equal(SeqSource.WriteTo, SeqConfig.GetSource(config));
    }

    [Fact]
    public void 外部站寫法_只有ApiKey由程式加Seq()
    {
        var config = Build(("Serilog:ApiKey", "k"), ("Serilog:SeqUrl", "http://seq"));
        Assert.Equal(SeqSource.ApiKey, SeqConfig.GetSource(config));
    }

    [Fact]
    public void WriteTo只有其他sink_仍看ApiKey()
    {
        var config = Build(("Serilog:WriteTo:0:Name", "Console"), ("Serilog:ApiKey", "k"), ("Serilog:SeqUrl", "http://seq"));
        Assert.Equal(SeqSource.ApiKey, SeqConfig.GetSource(config));
    }

    [Theory]
    [InlineData("", "http://seq")]
    [InlineData("k", "")]
    [InlineData(" ", "http://seq")]
    public void 缺ApiKey或SeqUrl_不寫Seq(string apiKey, string seqUrl)
    {
        var config = Build(("Serilog:ApiKey", apiKey), ("Serilog:SeqUrl", seqUrl));
        Assert.Equal(SeqSource.None, SeqConfig.GetSource(config));
    }

    [Fact]
    public void appsettings有預設SeqUrl()
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .Build();
        Assert.Equal("http://192.168.1.182:5341", config["Serilog:SeqUrl"]);
    }
}
