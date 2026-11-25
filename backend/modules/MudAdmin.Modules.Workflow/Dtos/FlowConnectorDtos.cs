namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程连接器视图对象（密钥不回显，仅给出是否已配置）</summary>
public class FlowConnectorVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>连接器编码</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>连接器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>基础地址（https）</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>HTTP 方法</summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>自定义 Header（JSON 数组）</summary>
    public string? Headers { get; set; }

    /// <summary>超时毫秒</summary>
    public int TimeoutMs { get; set; }

    /// <summary>重试次数</summary>
    public int RetryCount { get; set; }

    /// <summary>凭据类型（NONE/API_KEY/BEARER/BASIC/HMAC）</summary>
    public string CredentialType { get; set; } = string.Empty;

    /// <summary>是否已配置凭据密钥</summary>
    public bool HasCredentialSecret { get; set; }

    /// <summary>签名参数（JSON）</summary>
    public string? Signature { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>流程连接器业务对象（筛选 + 新增/修改）</summary>
public class FlowConnectorBo
{
    /// <summary>主键id（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>连接器编码（全局唯一）</summary>
    public string? Code { get; set; }

    /// <summary>连接器名称</summary>
    public string? Name { get; set; }

    /// <summary>基础地址（https）</summary>
    public string? BaseUrl { get; set; }

    /// <summary>HTTP 方法（GET/POST/PUT/PATCH，默认 POST）</summary>
    public string? Method { get; set; }

    /// <summary>自定义 Header（JSON 数组 [{name,value}]）</summary>
    public string? Headers { get; set; }

    /// <summary>超时毫秒（1000~60000，默认 10000）</summary>
    public int? TimeoutMs { get; set; }

    /// <summary>重试次数（0~5）</summary>
    public int? RetryCount { get; set; }

    /// <summary>凭据类型（NONE/API_KEY/BEARER/BASIC/HMAC）</summary>
    public string? CredentialType { get; set; }

    /// <summary>凭据密钥；同类型编辑且未显式清空时留空表示保留，切换类型必须重新输入。</summary>
    public string? CredentialSecret { get; set; }

    /// <summary>显式清空凭据密钥；非 NONE 类型清空后保存校验失败。</summary>
    public bool ClearCredentialSecret { get; set; }

    /// <summary>签名参数（JSON）</summary>
    public string? Signature { get; set; }

    /// <summary>是否启用（0停用 1启用，默认启用）</summary>
    public int? Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>连接器连通性测试入参（受控：仅允许相对路径，凭据由连接器配置决定）</summary>
public class FlowConnectorTestBo
{
    /// <summary>相对路径（空则直接调用基础地址）</summary>
    public string? Path { get; set; }

    /// <summary>请求体（JSON 文本，GET 忽略）</summary>
    public string? Body { get; set; }
}

/// <summary>连接器连通性测试结果</summary>
public class FlowConnectorTestVo
{
    /// <summary>是否成功</summary>
    public bool Success { get; set; }

    /// <summary>HTTP 状态码（失败且未拿到响应时为空）</summary>
    public int? StatusCode { get; set; }

    /// <summary>响应体（超过 64KB 时测试失败，不截断）</summary>
    public string? Body { get; set; }

    /// <summary>失败原因</summary>
    public string? Message { get; set; }
}

/// <summary>连接器下拉选项（设计器自动化动作引用）</summary>
public class FlowConnectorOptionVo
{
    /// <summary>连接器编码</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>连接器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>HTTP 方法</summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>基础地址</summary>
    public string BaseUrl { get; set; } = string.Empty;
}
