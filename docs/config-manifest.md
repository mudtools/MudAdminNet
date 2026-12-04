# 配置清单（config.manifest.json）

> 配套门禁：`backend/tests/RuoYi.ArchTests/ConfigManifestArchitectureTests.cs`
> 来源：配置治理硬约束（`docs/config-governance-remediation-plan.md`）

## 它解决什么问题

配置文件里最贵的不是"值写错了"，而是**键没人读**和**读的键没人声明**：

- 键没人读 → 运维以为改了就生效，实际是死配置（本轮审计 35 项里 21 项属于此类）；
- 读的键没人声明 → 代码 `GetSection("X")` 拿不到值后静默走默认分支。

`backend/config.manifest.json` 把"每个键归谁消费"变成可机检的事实，让配置评审从"人眼比对 160+ 个键"降级为"看门禁是否绿"。

## 文件格式

```jsonc
{
  "version": 1,
  "files": [
    {
      "path": "hosts/RuoYi.Api/appsettings.json", // 相对 backend/ 的路径
      "role": "base",                            // base=业务基线 / override=环境覆盖 / shared=跨宿主公共
      "entries": [
        {
          "section": "Cors",                     // 顶层节
          "consumer": "CorsOptions → WebPipelineExtensions.AddCors", // 谁读它
          "keys": ["Enabled", "AllowAnyOrigin"]  // 相对 section 的叶子键；空字符串表示节本身是标量
        },
        {
          "section": "Sms",
          "consumer": "SmsOptions → SmsSenderRouter",
          "dynamic": "Sms:Configs"               // 该前缀下允许任意子键（多厂商/路由表）
        }
      ]
    }
  ]
}
```

## 三条门禁

| 门禁 | 断言 | 失败含义 |
| --- | --- | --- |
| G-1 正向覆盖 | 配置文件中每个叶子键必须在 manifest 登记，或在框架白名单（`Logging` / `AllowedHosts` / `Urls` / `ConnectionStrings` / `Kestrel` / `Serilog`）内 | 出现了"没人认领"的配置键 |
| G-2 反向覆盖 | manifest 登记的键必须真实存在于对应文件 | 清单已腐烂（删了配置没删登记 / 改了键名） |
| G-3 归属校验 | `role=base` 的每个条目必须写明 `consumer` | 登记了但没人负责，等于换个地方藏死配置 |

## 维护约定

1. **加配置键 = 改两处**：配置文件 + `config.manifest.json`（写清消费方）。
2. 删除业务配置键时同步删除 manifest 条目；G-2 会兜底拦截漏删。
3. 多值表（多厂商、多路由、多任务）用 `dynamic` 声明前缀，避免把每个实例键都抄一遍。
4. 环境覆盖文件（`*.Development.json`）只登记"相对基线的差异键"，不必重复基线。
5. 安装向导产物 `appsettings.Install.json` 不入清单（运行期生成，内容由向导模板约束）。
6. 两宿主完全相同的嵌套块上移 `appsettings.Shared.json`（当前为 `Scheduling:Broadcast`），宿主只留差异键；
   `ConfigConsumptionArchitectureTests` 的嵌套共享节门禁会拦截再次复制。
7. **评审降噪**：无需运维决策的内部调优参数（框架微调/应急旋钮/算法参数）在 `consumer` 中以 `【内部调优】` 标注，
   或注明决策项与内部项的分界；配置评审时此类条目只需确认标注未过期，不必逐键审值。

## 已知取舍

- 门禁校验的是"键是否有人认领"，**不校验消费方代码是否真的绑定了该键**——后者需要 Roslyn 级分析，成本远高于收益。
- 新增一个 Options 类并绑定新节时，G-1 不会自动提醒补 manifest（因为配置文件里还没有该键）。约定：**先登记 manifest，再加配置值**。
