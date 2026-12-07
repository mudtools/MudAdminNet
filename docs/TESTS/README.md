# docs/TESTS —— 测试工程文档索引

本目录存放 MudAdmin.Net 后端测试体系的规划、治理与执行方案。与 `docs/需求说明-0X-*.md`（定义"做什么"）互补，本目录只定义"如何验证做得对"。

| 文档 | 说明 |
| --- | --- |
| [系统测试完善方案-v1.0.md](./系统测试完善方案-v1.0.md) | 基于 2026-12-07 测试工程审查结论，结合现有架构能力制定的系统级测试完善方案（门禁、覆盖率、漏测补齐、质量工程、TestKit、路线图与验收指标）。 |

## 阅读顺序

1. 先读主方案的「第一章 摘要」与「第二章 现状问题清单」了解背景；
2. 执行侧读「第四章 门禁与执行治理」「第五章 漏测补齐」；
3. 质量侧读「第六章 测试质量工程」「第七章 共享测试基础设施」；
4. 排期与管理侧读「第十一章 路线图」「第十二章 度量与验收」；
5. 想知道“现在实际跑成什么样”直接看「附录 E 阶段 0 执行记录」。

## 关联基线

- 架构骨架与硬约束：`backend/AGENTS.md`
- 需求基线：`docs/需求说明-01~06-*.md`
- 契约夹具：`docs/contracts/*.json`（单元测试按仓库根路径加载，禁止移动/删除）
- 现有门禁脚本：`backend/tools/gate.ps1`（Fast/Full/Nightly 三档）、`backend/tools/contract-gate.ps1`
- 覆盖率工具：`backend/tools/coverage.runsettings`（采集配置）、`coverage-report.ps1`（跨套件合并 + 阈值校验）、`coverage-thresholds.json`（棘轮下限）
- 现有工具：`backend/tools/SeedDiff`、`SeedSmoke`、`GenCompileSmoke`、`AiVectorProviderSmoke`

> 本目录文档随测试体系演进维护；每次门禁或测试标准变更需同步更新主方案与 `backend/AGENTS.md`。
