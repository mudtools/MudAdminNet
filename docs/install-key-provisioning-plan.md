# 安装期部署密钥自动供给方案

> 状态：已实施。范围：Jwt 签名密钥与字段加密口令在安装阶段由安装程序随机生成，运维不再手工配置生产密钥。

## 1. 背景与问题

生产部署要求 `Jwt:IssuerSigningKey`（≥32 字节）与 `Encryption:Password`（16/24/32 字节）由部署注入，当前依赖运维手工生成，存在三类现实风险：

1. 人工生成的密钥强度不可控（弱口令、可猜测短语）；
2. 跨环境复用同一密钥（开发/测试/生产一把钥匙）；
3. 密钥经聊天记录、文档、工单传递，扩散面不可控。

安装向导是部署配置（`appsettings.Install.json`）的天然写入点，且该文件已被 `.gitignore`（`publish/`）覆盖，密钥落盘不会进仓库。因此由安装程序在全新安装时强制随机生成密钥并落盘，是最小代价的正确解。

## 2. 密钥分类与策略

| 密钥 | 性质 | 策略 |
| ---- | ---- | ---- |
| `Jwt:IssuerSigningKey` | 令牌签名，不绑定业务数据，只需全集群一致 | 全新安装随机生成（48 字节随机 → Base64，64 字符） |
| `Encryption:Password` | **数据绑定密钥**：`sys_ai_model.api_key` 等字段 AES 加密落库 | 全新安装随机生成（32 字符，AES-256）；已有部署绝不重新生成 |
| `ApiDecrypt:PrivateKey` | 请求解密私钥，前端持配对公钥（构建期分发） | **不自动生成**：默认关闭，启用属运维显式决策，密钥对由部署注入并同步公钥到前端构建 |
| 开发示例密钥（`appsettings.Shared.Development.json`） | 与前端 `.env.development` 固定配对，仅随开发环境加载（发布产物不携带） | **保持不变**，不随机化 |

## 3. 判定流程（写入部署配置前）

```
文件中已有该键 ──► 沿用既有值（不覆盖、不生成）      ← 重试/重装/升级场景
运行配置已有值 ──► 不落盘（部署托管：环境变量优先）   ← 容器/编排注入场景
      （环境变量 / Development 覆盖文件）
两者皆无      ──► 加密数据防线检查 ──► 随机生成并写入
```

- "运行配置已有值"取自进程当前配置栈（`IConfiguration`），因此开发环境因 `appsettings.Shared.Development.json` 的示例值天然走"不落盘"分支——安装生成的密钥只在生产形态（无环境覆盖文件、无环境变量）下出现。
- 环境变量注入的密钥优先于文件（配置加载顺序保证），安装程序不把环境变量值复制进文件，避免双源漂移。

## 4. 生成算法

- **JWT 签名密钥**：`RandomNumberGenerator.GetBytes(48)` → Base64（64 个 ASCII 字符，UTF-8 下 64 字节，满足 ≥32 字节）。
- **字段加密口令**：`RandomNumberGenerator.GetString(alphabet, 32)`，字符集为去除易混淆字符（`0/O/1/l/I`）的大小写字母数字，UTF-8 下恰好 32 字节（AES-256 要求 16/24/32）。

生成逻辑收敛在 `InstallSecretProvisioner`（纯函数 + 加密随机数），单测覆盖长度、字符集与判定分支。

## 5. 加密数据防线

`Encryption:Password` 重新生成会使既有密文永久不可解密。因此在**需要生成**该口令时（即文件与运行配置都未提供），先检查库中是否已有加密数据：

```sql
SELECT COUNT(1) FROM sys_ai_model WHERE api_key IS NOT NULL AND api_key <> ''
```

- 计数 > 0：抛出业务异常中止配置写入，提示恢复原配置文件或手工注入原口令。
- 计数为 0（全新库）或表尚未建立：正常生成。
- 该检查以 `sys_ai_model.api_key` 作为加密数据存在的代理信号——安装种子不含 AI 模型密钥，AI 资产在安装完成后的启动同步阶段才写入，因此信号可靠。

## 6. 多宿主一致性

- Api、JobWorker 与 AiWorker 共享同一份连接配置的分发快照（`appsettings.Install.json`），密钥随文件一并分发，各宿主自动一致。
- 环境变量托管部署时，由编排保证各宿主注入相同密钥。
- **警示**：切换环境形态（如删除 Local 覆盖文件改用 Install.json 密钥）会使字段加密密钥漂移，必须手工迁移口令；`ConfigConsistencyValidator` 只校验密钥存在性，无法感知漂移。

## 7. 运维要求

1. `appsettings.Install.json` 即密钥载体：必须纳入与数据库同级别的备份策略，安装完成页会提示备份。
2. 限制文件权限（Windows ACL 收敛到服务账号；Unix 0600）。
3. 该文件不得进仓库、不得经明文渠道传递；`.gitignore` 已覆盖 `publish/`。
4. 密钥轮换属变更操作：JWT 密钥轮换需全实例同步；Encryption 口令轮换需数据重加密迁移工具，不在安装向导范围内。

## 8. 实施清单（本次落地）

| 项 | 位置 |
| --- | --- |
| 生成器（纯函数） | `framework/MudAdmin.Infrastructure/Install/InstallSecretProvisioner.cs`（新增） |
| 写入与判定 | `framework/MudAdmin.Install/Execution/InstallConfigPublisher.cs` `WriteConfigFileAsync` / `ProvisionInstallSecrets` |
| 加密数据防线 | 同上，`EnsureNoExistingEncryptedData` |
| 安装状态标记 | `InstallState.SecretsProvisioned` → `InstallStatusVo.SecretsProvisioned` |
| 前端完成页提示 | `frontend/admin/src/views/_core/install/index.vue`（`.notice.info`，仅本次生成时显示）+ 中英文 i18n |
| 单元测试 | `tests/MudAdmin.UnitTests/Install/InstallSecretProvisionerTests.cs`（新增） |
| 文档 | `backend/README.md` 密钥治理说明 |

## 9. 范围外（后续增强）

- `ApiDecrypt` 密钥对的自动生成与公钥导出（需先打通前端构建期公钥注入链路）。
- Encryption 口令轮换与数据重加密工具。
- 密钥托管到外部 KMS（当前落盘文件已满足单机与容器挂载形态）。
