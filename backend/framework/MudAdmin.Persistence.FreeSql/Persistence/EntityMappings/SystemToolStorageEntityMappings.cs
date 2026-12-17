using MudAdmin.Domain.System;
using MudAdmin.Domain.Tool;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 工具与存储域实体映射（代码生成表/对象存储/单据规则）。列名/长度以源端 Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// </summary>
public sealed class SystemToolStorageEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── 代码生成：gen_table / gen_table_column ─────────────────────────
        Map<MudAdmin.Domain.Tool.GenTable>(fsql, "gen_table", ["Columns", "IsCrud", "PrimaryColumn", "DomainEvents"], a =>
        {
            a.Property(p => p.TableId).Name("table_id").IsPrimary(true).IsIdentity(false).Position(1);
            a.Property(p => p.DataName).Name("data_name").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.TableName).Name("table_name").IsNullable(false).StringLength(200).Position(3);
            a.Property(p => p.TableComment).Name("table_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ClassName).Name("class_name").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.TplCategory).Name("tpl_category").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.FrontendType).Name("frontend_type").IsNullable(true).StringLength(20).Position(7);
            a.Property(p => p.PackageName).Name("package_name").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.ModuleName).Name("module_name").IsNullable(true).StringLength(30).Position(9);
            a.Property(p => p.BusinessName).Name("business_name").IsNullable(true).StringLength(30).Position(10);
            a.Property(p => p.FunctionName).Name("function_name").IsNullable(true).StringLength(50).Position(11);
            a.Property(p => p.FunctionAuthor).Name("function_author").IsNullable(true).StringLength(50).Position(12);
            a.Property(p => p.GenType).Name("gen_type").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.GenPath).Name("gen_path").IsNullable(true).StringLength(200).Position(14);
            a.Property(p => p.Options).Name("options").IsNullable(true).StringLength(1000).Position(15);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(21);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
        });

        Map<MudAdmin.Domain.Tool.GenTableColumn>(fsql, "gen_table_column",
            ["IsPrimaryKey", "DomainEvents"], a =>
        {
            a.Property(p => p.ColumnId).Name("column_id").IsPrimary(true).IsIdentity(false).Position(1);
            a.Property(p => p.TableId).Name("table_id").IsNullable(true).Position(2);
            a.Property(p => p.ColumnName).Name("column_name").IsNullable(true).StringLength(200).Position(3);
            a.Property(p => p.ColumnComment).Name("column_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ColumnType).Name("column_type").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.JavaType).Name("java_type").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.JavaField).Name("java_field").IsNullable(true).StringLength(200).Position(7);
            a.Property(p => p.IsPk).Name("is_pk").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.IsIncrement).Name("is_increment").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.IsRequired).Name("is_required").IsNullable(true).StringLength(1).Position(10);
            a.Property(p => p.IsInsert).Name("is_insert").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.IsEdit).Name("is_edit").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.IsList).Name("is_list").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.IsQuery).Name("is_query").IsNullable(true).StringLength(1).Position(14);
            a.Property(p => p.QueryType).Name("query_type").IsNullable(true).StringLength(200).Position(15);
            a.Property(p => p.HtmlType).Name("html_type").IsNullable(true).StringLength(200).Position(16);
            a.Property(p => p.DictType).Name("dict_type").IsNullable(true).StringLength(200).Position(17);
            a.Property(p => p.Sort).Name("sort").IsNullable(true).Position(18);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(19);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(20);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(21);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(22);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(23);
        });

        Map<SysOss>(fsql, "sys_oss", [], a =>
        {
            a.Property(p => p.OssId).Name("oss_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FileName).Name("file_name").IsNullable(false).StringLength(255).Position(2);
            a.Property(p => p.OriginalName).Name("original_name").IsNullable(false).StringLength(255).Position(3);
            a.Property(p => p.FileSuffix).Name("file_suffix").IsNullable(true).StringLength(10).Position(4);
            a.Property(p => p.Url).Name("url").IsNullable(true).StringLength(500).Position(5);
            a.Property(p => p.Service).Name("service").IsNullable(true).StringLength(20).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);
        });

        // ── OSS 配置 ─────────────────────────────────────────
        Map<SysOssConfig>(fsql, "sys_oss_config", ["IsDefault", "DomainEvents"], a =>
        {
            a.Property(p => p.OssConfigId).Name("oss_config_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ConfigKey).Name("config_key").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.AccessKey).Name("access_key").IsNullable(true).StringLength(255).Position(3);
            a.Property(p => p.SecretKey).Name("secret_key").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.BucketName).Name("bucket_name").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.Prefix).Name("prefix").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.Domain).Name("domain").IsNullable(true).StringLength(255).Position(7);
            a.Property(p => p.Endpoint).Name("endpoint").IsNullable(true).StringLength(255).Position(8);
            a.Property(p => p.IsHttps).Name("is_https").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.Region).Name("region").IsNullable(true).StringLength(255).Position(10);
            a.Property(p => p.AccessPolicy).Name("access_policy").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.Ext1).Name("ext1").IsNullable(true).StringLength(255).Position(13);
            a.Property(p => p.Ext2).Name("ext2").IsNullable(true).StringLength(255).Position(14);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(21);
        });

        // ── 单据编号规则 ─────────────────────────────────────
        Map<SysBillRule>(fsql, "sys_bill_rule", ["IsUnique", "IsDisabled", "Template", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RuleCode).Name("rule_code").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.RuleName).Name("rule_name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.Category).Name("category").IsNullable(true).StringLength(64).Position(4);
            a.Property(p => p.SegmentsJson).Name("segments").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.UniqueFlag).Name("unique_flag").IsNullable(false).StringLength(1).Position(6);
            a.Property(p => p.TimeZone).Name("time_zone").IsNullable(true).StringLength(64).Position(7);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(8);
            a.Property(p => p.Sort).Name("sort").IsNullable(false).Position(9);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);

            a.Index("idx_sys_bill_rule_status", "status");
        });

        // ── 单据编号计数器（物理删除，无逻辑删除列）──────────
        Map<SysBillRuleSequence>(fsql, "sys_bill_rule_sequence", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RuleId).Name("rule_id").IsNullable(false).Position(2);
            a.Property(p => p.CurrentValue).Name("current_value").IsNullable(false).Position(3);
            a.Property(p => p.CurrentPeriod).Name("current_period").IsNullable(false).StringLength(20).Position(4);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(5);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);
        });

    }
}
