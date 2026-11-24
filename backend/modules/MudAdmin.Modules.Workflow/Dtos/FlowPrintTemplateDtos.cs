namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>打印模板视图对象</summary>
public class FlowPrintTemplateVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>模板名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>表单表头id</summary>
    public long FormId { get; set; }

    /// <summary>表单编码</summary>
    public string? FormCode { get; set; }

    /// <summary>表单名称</summary>
    public string? FormName { get; set; }

    /// <summary>绑定的表单版本</summary>
    public long FormVersionId { get; set; }

    /// <summary>表单版本号（展示用 vN）</summary>
    public int FormVersion { get; set; }

    /// <summary>模板引擎（WORD/HTML）</summary>
    public string Engine { get; set; } = string.Empty;

    /// <summary>模板文件（sys_oss.id）</summary>
    public long TemplateOssId { get; set; }

    /// <summary>字段映射（JSON 对象）</summary>
    public string FieldMapping { get; set; } = "{}";

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>打印模板业务对象（新增/修改）</summary>
public class FlowPrintTemplateBo
{
    /// <summary>主键id（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>模板名称（同一表单版本内唯一）</summary>
    public string? Name { get; set; }

    /// <summary>表单表头id</summary>
    public long? FormId { get; set; }

    /// <summary>绑定的表单版本</summary>
    public long? FormVersionId { get; set; }

    /// <summary>模板引擎（WORD/HTML）</summary>
    public string? Engine { get; set; }

    /// <summary>模板文件（sys_oss.id）</summary>
    public long? TemplateOssId { get; set; }

    /// <summary>字段映射（JSON 对象）</summary>
    public string? FieldMapping { get; set; }

    /// <summary>是否启用（0停用 1启用，默认启用）</summary>
    public int? Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>打印渲染入参：按单据渲染</summary>
public class FlowPrintRenderBo
{
    /// <summary>单据id（flow_form_data.id）</summary>
    public long? DataId { get; set; }

    /// <summary>输出格式（PDF 默认；DOCX 仅 WORD 引擎）</summary>
    public string? OutputFormat { get; set; }
}

/// <summary>表单结构 AI 生成入参</summary>
public class FlowFormAiSchemaBo
{
    /// <summary>业务描述</summary>
    public string? Prompt { get; set; }

    /// <summary>已有结构（非空表示增量调整）</summary>
    public string? ExistingSchema { get; set; }
}

/// <summary>表单结构 AI 生成结果（Schema 仍需前端确认后走保存校验）</summary>
public class FlowFormAiSchemaVo
{
    /// <summary>是否成功</summary>
    public bool Success { get; set; }

    /// <summary>生成的 rule JSON（成功时；已通过服务端结构校验）</summary>
    public string? Schema { get; set; }

    /// <summary>失败原因</summary>
    public string? Message { get; set; }

    /// <summary>实际使用的模型</summary>
    public string? ModelKey { get; set; }
}
