# 评审清单

## 自动化门禁（PR 会跑，无需人工勾选）

- 后端交付门禁 `./tools/gate.ps1`（发布前 `-Profile Full`）；前端 `pnpm lint && pnpm typecheck && pnpm test:unit`。
- 注释硬门禁 `CommentHygieneArchitectureTests`：G-1 禁用标记 / G-2 装饰线 / G-3a、G-3b 连续注释块 / G-4 `docs/` 指针 / G-5 行宽。
- nightly 只读度量 `backend/tools/comment-audit.ps1`（趋势与排行榜，不阻断）。

## 人工评审（机器判不了的条目，逐条确认）

- [ ] 被删除的每条注释，是否都能回答「保留它是否会防止一个真实 bug」？
- [ ] 是否删掉了并发 / 安全 / 协议 / 资源四类例外中的内容？
- [ ] 新增或保留的上游溯源是否收敛到文件头一行？
- [ ] 是否把 `AGENTS.md` 已有的规则又复述了一遍？
- [ ] 契约层改动是否只涉及调用方需要的信息，没有写实现策略？
- [ ] 新增/删除字典类型是否同步后端种子与 `DictEnum`（`pnpm check:dict-registry` 双向校验）？
- [ ] 新增业务枚举是否已改用字典渲染，或在 `frontend/scripts/dict-hardcode-allowlist.json` 登记豁免原因？
- [ ] `git diff` 过滤注释行后是否为空（即改动只落在注释上）？
