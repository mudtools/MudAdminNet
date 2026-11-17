using FreeSql;

// 探针 v3：GetComparisonDDLStatements 是否触发 ConfigEntity/Property 事件？
var dbFile = Path.Combine(Path.GetTempPath(), $"freesql-probe3-{Guid.NewGuid():N}.db");
var fsql = new FreeSqlBuilder()
    .UseConnectionString(DataType.Sqlite, $"Data Source={dbFile}")
    .UseAutoSyncStructure(false)
    .UseNameConvert(FreeSql.Internal.NameConvertType.PascalCaseToUnderscoreWithLower)
    .Build();

int fired = 0;
fsql.Aop.ConfigEntityProperty += (_, e) =>
{
    fired++;
    if (e.EntityType == typeof(PocUser) && e.Property.Name == "PocUserId")
    {
        e.ModifyResult!.IsPrimary = true;
    }
};

// A) 无 DB 依赖的 DDL 分析预热
var ddl = fsql.CodeFirst.GetComparisonDDLStatements(typeof(PocUser));
Console.WriteLine($"[warm-up] GetComparisonDDLStatements fired={fired}, ddl=\n{ddl}");
ShowPrimary(fsql, typeof(PocUser), "after warm-up");

// B) 若未触发，退化为首次真实查询触发（此处验证 real select 是否触发）
if (fired == 0)
{
    var any = fsql.Select<PocUser>().Where(_ => false).ToList(); // 0 rows, no table needed? (sqlite: 无表会报错)
    Console.WriteLine($"[select warm] fired={fired}");
    ShowPrimary(fsql, typeof(PocUser), "after select warm");
}

File.Delete(dbFile);
Console.WriteLine("probe v3 ok");

static void ShowPrimary(IFreeSql fsql, Type type, string label)
{
    var table = fsql.CodeFirst.GetTableByEntity(type);
    var pks = table?.Columns.Values.Where(c => c.Attribute?.IsPrimary == true).Select(c => c.CsName).ToArray();
    Console.WriteLine($"[Primary] {label} -> {(pks is { Length: > 0 } ? string.Join(",", pks) : "(none)")}");
}

public class PocUser
{
    public long PocUserId { get; set; }
    public string? Name { get; set; }
}