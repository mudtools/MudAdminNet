using RuoYi.Domain.Gen;

namespace RuoYi.Infrastructure.Persistence.EntityMappings;

/// <summary>代码生成模块（gen_*）实体映射</summary>
public static partial class EntityMappings
{
    private static void ConfigureGen(IFreeSql fsql)
    {
        Map<GenTable>(fsql, "gen_table", ["DomainEvents"], a =>
        {
            a.Property(p => p.TableId).Name("table_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DataName).Name("data_name").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.TableName).Name("table_name").IsNullable(true).StringLength(200).Position(3);
            a.Property(p => p.TableComment).Name("table_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ClassName).Name("class_name").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.TplCategory).Name("tpl_category").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.FrontendType).Name("frontend_type").IsNullable(true).StringLength(64).Position(7);
            a.Property(p => p.PackageName).Name("package_name").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.ModuleName).Name("module_name").IsNullable(true).StringLength(30).Position(9);
            a.Property(p => p.BusinessName).Name("business_name").IsNullable(true).StringLength(30).Position(10);
            a.Property(p => p.FunctionName).Name("function_name").IsNullable(true).StringLength(50).Position(11);
            a.Property(p => p.FunctionAuthor).Name("function_author").IsNullable(true).StringLength(50).Position(12);
            a.Property(p => p.GenType).Name("gen_type").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.GenPath).Name("gen_path").IsNullable(true).StringLength(200).Position(14);
            a.Property(p => p.Options).Name("options").IsNullable(true).StringLength(1000).Position(15);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(16);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(17);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(18);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(19);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(20);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(21);

            a.Index("idx_gen_table_table_name", "table_name");
        });

        Map<GenTableColumn>(fsql, "gen_table_column", ["DomainEvents"], a =>
        {
            a.Property(p => p.ColumnId).Name("column_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TableId).Name("table_id").IsNullable(true).Position(2);
            a.Property(p => p.ColumnName).Name("column_name").IsNullable(true).StringLength(200).Position(3);
            a.Property(p => p.ColumnComment).Name("column_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ColumnType).Name("column_type").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.JavaType).Name("java_type").IsNullable(true).StringLength(100).Position(6);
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

            a.Index("idx_gen_table_column_table_id", "table_id");
        });
    }
}
