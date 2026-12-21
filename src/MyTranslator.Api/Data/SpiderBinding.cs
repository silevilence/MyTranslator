namespace MyTranslator.Api.Data;

/// <summary>外部任务的唯一绑定。凭据和同步材料不随任务摘要返回。</summary>
public sealed class SpiderBinding
{
    public Guid TaskId { get; set; }
    public string ServiceUrl { get; set; } = null!;
    public string RemoteId { get; set; } = null!;
    public string ProtectedToken { get; set; } = null!;
    public string StateJson { get; set; } = null!;
}
