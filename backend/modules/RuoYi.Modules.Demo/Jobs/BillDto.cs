using RuoYi.Api.Contracts.Scheduling;
using System.Text.Json.Serialization;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// 账单 DTO（对应源端 org.dromara.job.entity.BillDTO record）。
/// JSON 字段名与源端 fastjson 驼峰序列化对齐：billId / billChannel / billDate / billAmount。
/// </summary>
public sealed record BillDto(
    [property: JsonPropertyName("billId")] long BillId,
    [property: JsonPropertyName("billChannel")] string BillChannel,
    [property: JsonPropertyName("billDate")] string BillDate,
    [property: JsonPropertyName("billAmount")] decimal BillAmount);