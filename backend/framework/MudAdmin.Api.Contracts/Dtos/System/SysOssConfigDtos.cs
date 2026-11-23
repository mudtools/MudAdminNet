namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>对象存储配置视图（对应源 SysOssConfigVo）</summary>
public class SysOssConfigVo
{
    /// <summary>主键</summary>
    public long OssConfigId { get; set; }

    /// <summary>配置key</summary>
    public string? ConfigKey { get; set; }

    /// <summary>accessKey</summary>
    public string? AccessKey { get; set; }

    /// <summary>secretKey</summary>
    public string? SecretKey { get; set; }

    /// <summary>桶名称</summary>
    public string? BucketName { get; set; }

    /// <summary>前缀</summary>
    public string? Prefix { get; set; }

    /// <summary>自定义域名（domain_url）</summary>
    public string? Domain { get; set; }

    /// <summary>访问站点</summary>
    public string? Endpoint { get; set; }

    /// <summary>是否https（Y=是,N=否）</summary>
    public string? IsHttps { get; set; }

    /// <summary>域</summary>
    public string? Region { get; set; }

    /// <summary>是否默认（Y=是,N=否）</summary>
    public string? Status { get; set; }

    /// <summary>桶权限类型（0=private 1=public 2=custom）</summary>
    public string? AccessPolicy { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext1 { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext2 { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>对象存储配置业务对象（对应源 SysOssConfigBo；含列表筛选项）</summary>
public class SysOssConfigBo
{
    /// <summary>主键（编辑必填）</summary>
    public long? OssConfigId { get; set; }

    /// <summary>配置key</summary>
    public string? ConfigKey { get; set; }

    /// <summary>accessKey</summary>
    public string? AccessKey { get; set; }

    /// <summary>secretKey</summary>
    public string? SecretKey { get; set; }

    /// <summary>桶名称</summary>
    public string? BucketName { get; set; }

    /// <summary>前缀</summary>
    public string? Prefix { get; set; }

    /// <summary>自定义域名</summary>
    public string? Domain { get; set; }

    /// <summary>访问站点</summary>
    public string? Endpoint { get; set; }

    /// <summary>是否https（Y=是,N=否）</summary>
    public string? IsHttps { get; set; }

    /// <summary>域</summary>
    public string? Region { get; set; }

    /// <summary>是否默认（Y=是,N=否）</summary>
    public string? Status { get; set; }

    /// <summary>桶权限类型（0=private 1=public 2=custom）</summary>
    public string? AccessPolicy { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext1 { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext2 { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
