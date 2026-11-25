import type { AiModel } from '@/api/system/ai-model/model';

/**
 * 供应商预设：**纯前端静态输入辅助**，不落库、不建接口、不进字典。
 *
 * 维护约定：
 * 1. 只放**长期稳定**的通用模型名，不追新（新模型用户可手输）；
 * 2. 每个预设必须带 `docsUrl`，UI 显示"以官方文档为准"，避免预设过期后成为唯一事实来源；
 * 3. 每季度核对一次，端点变更以官方文档为准；发现失效直接删条目，不留历史。
 *
 * 最后核对：2026-11-25（各厂商官方文档）。上游模型下线很快（如 DeepSeek 的
 * deepseek-chat/deepseek-reasoner 已于 2026-07-24 停用、Kimi 的 moonshot-v1 系列已下线），
 * 套用后请先点「测试连接」确认模型名仍可用。
 *
 * 预设只决定"填什么"，不决定"允许什么"：套用后每个字段仍可手改，后端也不对 provider 做强枚举校验。
 */

/** 单个上游模型 */
export interface ProviderModelPreset {
  /** 上游模型名（传给 OpenAI 兼容端点的 model 参数） */
  name: string;
  /** 下拉展示名 */
  label: string;
  /** 该模型是否支持工具调用（缺省沿用表单当前值） */
  supportsTools?: 'N' | 'Y';
}

/** 单个供应商预设 */
export interface ProviderPreset {
  /** provider 字段值（仅展示与统计，后端不做分支） */
  key: string;
  label: string;
  /**
   * 厂商图标（Iconify 名称，如 `simple-icons:deepseek`）。
   * 图标为离线打包：需在源码里以字符串字面量出现，`generate-offline-icons` 脚本才会收集；
   * 无官方品牌的厂商用语义图标兜底，不引远程图标。
   */
  icon: string;
  /** OpenAI 兼容根地址（含版本段） */
  baseUrl: string;
  /** 官方文档（用户可自行核对） */
  docsUrl: string;
  /** 特殊说明：如"模型名需填推理接入点 ID" */
  note?: string;
  /** 是否必须密钥（本地推理为 false） */
  requiresApiKey: boolean;
  /** 建议超时（秒），缺省不动表单值 */
  timeoutSeconds?: number;
  models: ProviderModelPreset[];
}

export const PROVIDER_PRESETS: ProviderPreset[] = [
  {
    key: 'deepseek',
    label: 'DeepSeek',
    icon: 'simple-icons:deepseek',
    baseUrl: 'https://api.deepseek.com/v1',
    docsUrl: 'https://api-docs.deepseek.com/zh-cn/quick_start/pricing',
    note: 'deepseek-chat / deepseek-reasoner 已于 2026-07-24 停用，改用 v4 系列模型名',
    requiresApiKey: true,
    models: [
      { name: 'deepseek-v4-pro', label: 'DeepSeek V4 Pro（旗舰）' },
      { name: 'deepseek-flash', label: 'DeepSeek V4.1 Flash（快速）' },
    ],
  },
  {
    key: 'qwen',
    label: '通义千问（百炼）',
    icon: 'simple-icons:qwen',
    baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
    docsUrl: 'https://help.aliyun.com/zh/model-studio/core-concepts',
    note: '端点必须带 compatible-mode 段（兼容模式），少了会 404；密钥按地域创建，跨区域不可用',
    requiresApiKey: true,
    models: [
      { name: 'qwen4-max', label: 'Qwen4 Max（效果优先）' },
      { name: 'qwen3.7-plus', label: 'Qwen3.7 Plus（均衡）' },
      { name: 'qwen3.8-flash', label: 'Qwen3.8 Flash（成本优先）' },
    ],
  },
  {
    key: 'zhipu',
    label: '智谱 GLM',
    icon: 'ri:zhipu-ai-fill',
    baseUrl: 'https://open.bigmodel.cn/api/paas/v4',
    docsUrl: 'https://docs.bigmodel.cn/cn/guide/start/model-overview',
    note: '版本段是 /v4，不是 /v1；GLM-5.4 尚未开放 API，以官方模型列表为准',
    requiresApiKey: true,
    models: [
      { name: 'glm-5.3', label: 'GLM-5.3（旗舰）' },
      { name: 'glm-5.3-flash', label: 'GLM-5.3-Flash（普惠多模态）' },
      { name: 'glm-4.7-flash', label: 'GLM-4.7-Flash（免费档）' },
    ],
  },
  {
    key: 'moonshot',
    label: 'Moonshot Kimi',
    icon: 'simple-icons:kimi',
    baseUrl: 'https://api.moonshot.cn/v1',
    docsUrl: 'https://platform.kimi.com/docs',
    note: 'moonshot-v1 / kimi-latest 已下线；K2 系列仅老账号过渡可用（2026 年底下线），新账号请用 K3 系列',
    requiresApiKey: true,
    models: [
      { name: 'kimi-k3.1-pro', label: 'Kimi K3.1 Pro（旗舰，1M 上下文）' },
      { name: 'kimi-k3.1-pro-highspeed', label: 'Kimi K3.1 Pro 高速版' },
      { name: 'kimi-k3', label: 'Kimi K3（上一代旗舰）' },
    ],
  },
  {
    key: 'siliconflow',
    label: '硅基流动',
    // 无官方品牌图标，用语义图标兜底
    icon: 'lucide:cpu',
    baseUrl: 'https://api.siliconflow.cn/v1',
    docsUrl: 'https://docs.siliconflow.cn/',
    note: '模型 ID 形如 厂商/模型（含大小写），从模型广场复制最稳；模型标识会自动转成连字符形式',
    requiresApiKey: true,
    models: [
      { name: 'deepseek-ai/DeepSeek-V4-Pro', label: 'DeepSeek V4 Pro' },
      { name: 'Qwen/Qwen3-VL-32B-Instruct', label: 'Qwen3 VL 32B Instruct' },
      { name: 'zai/GLM-5.3', label: 'GLM-5.3' },
    ],
  },
  {
    key: 'volces',
    label: '火山方舟（豆包）',
    icon: 'simple-icons:bytedance',
    baseUrl: 'https://ark.cn-beijing.volces.com/api/v3',
    docsUrl: 'https://www.volcengine.com/docs/82379',
    note: '模型名可填模型 ID（如 doubao-seed-2-1-pro-260915），也可填控制台创建的推理接入点 ID（ep-xxxxxxxx）',
    requiresApiKey: true,
    models: [
      { name: 'doubao-seed-2-1-pro-260915', label: 'Doubao Seed 2.1 Pro' },
      { name: 'doubao-seed-2-1-lite-260915', label: 'Doubao Seed 2.1 Lite' },
    ],
  },
  {
    key: 'hunyuan',
    label: '腾讯混元',
    icon: 'simple-icons:tencentqq',
    baseUrl: 'https://tokenhub.tencentmaas.com/v1',
    docsUrl: 'https://cloud.tencent.com/document/product/1823/130079',
    note: '混元已整体迁至 TokenHub（模型改名为 Hy 系列）：旧端点 api.hunyuan.cloud.tencent.com/v1 仅存量模型可用，hunyuan-*-latest 在 TokenHub 不再提供；广州站与新加坡站 Key 不互通',
    requiresApiKey: true,
    models: [
      { name: 'hy4', label: 'Hy4（旗舰）' },
      { name: 'hy4-flash', label: 'Hy4 Flash（快速）' },
      { name: 'hy3', label: 'Hy3（上一代）' },
    ],
  },
  {
    key: 'qianfan',
    label: '百度千帆',
    icon: 'simple-icons:baidu',
    baseUrl: 'https://qianfan.baidubce.com/v2',
    docsUrl: 'https://cloud.baidu.com/doc/qianfan-docs/s/7m95lyy43',
    note: '版本段是 /v2；部分模型需先在控制台开通（千帆同时托管 DeepSeek/GLM 等第三方模型）',
    requiresApiKey: true,
    models: [
      { name: 'ernie-5.1', label: 'ERNIE 5.1' },
      { name: 'ernie-5.5-flash-preview', label: 'ERNIE 5.5 Flash（预览）' },
      { name: 'deepseek-v4-pro', label: 'DeepSeek V4 Pro（托管）' },
    ],
  },
  {
    key: 'minimax',
    label: 'MiniMax',
    icon: 'simple-icons:minimax',
    baseUrl: 'https://api.minimaxi.com/v1',
    docsUrl: 'https://platform.minimaxi.com/document',
    note: '国内站域名是 api.minimaxi.com，海外站为 api.minimax.io；密钥按区域创建，不可混用',
    requiresApiKey: true,
    models: [
      { name: 'MiniMax-M3', label: 'MiniMax M3（旗舰，1M 上下文）' },
      { name: 'MiniMax-M3.1-Flash', label: 'MiniMax M3.1 Flash（快速）' },
    ],
  },
  {
    key: 'antling',
    label: '蚂蚁百灵（Ling）',
    icon: 'simple-icons:alipay',
    baseUrl: 'https://api.ant-ling.com/v1',
    docsUrl: 'https://developer.ant-ling.com/zh-CN/docs',
    note: '模型名区分大小写（如 Ling-3.2-flash）；按用户维度限流，超限返回 429；非流式易超时，建议流式调用',
    requiresApiKey: true,
    models: [
      {
        name: 'Ling-3.2-flash',
        label: 'Ling-3.2-flash（多模态旗舰，1M 上下文）',
      },
      {
        name: 'Ling-3.1-flash',
        label: 'Ling-3.1-flash（通用 Agent，1M 上下文）',
      },
      {
        name: 'Ling-3.0-flash-VL',
        label: 'Ling-3.0-flash-VL（视觉理解，256K）',
      },
      { name: 'Ling-3.0-flash', label: 'Ling-3.0-flash（高性价比高速）' },
      { name: 'Ling-3.0-tiny', label: 'Ling-3.0-tiny（轻量端侧）' },
    ],
  },
  {
    key: 'stepfun',
    label: '阶跃星辰',
    // 无官方品牌图标，用语义图标兜底
    icon: 'lucide:sparkles',
    baseUrl: 'https://api.stepfun.com/v1',
    docsUrl: 'https://platform.stepfun.com/docs/zh/guides/developer/openai',
    requiresApiKey: true,
    models: [
      { name: 'step-5-preview', label: 'Step-5 Preview（旗舰，1M 上下文）' },
      { name: 'step-3.7-flash', label: 'Step-3.7 Flash（多模态推理）' },
      { name: 'step-3.5-flash', label: 'Step-3.5 Flash（高速推理）' },
    ],
  },
  {
    key: 'ollama',
    label: 'Ollama（本地）',
    icon: 'simple-icons:ollama',
    baseUrl: 'http://localhost:11434/v1',
    docsUrl: 'https://github.com/ollama/ollama/blob/main/docs/openai.md',
    note: '本地推理不校验密钥：密钥可留空（仅本地/内网端点允许留空）；模型名即 ollama list 里的名称',
    requiresApiKey: false,
    timeoutSeconds: 120,
    models: [
      { name: 'qwen3:8b', label: 'Qwen3 8B（本地，中文）' },
      { name: 'gpt-oss:20b', label: 'GPT-OSS 20B（本地，通用）' },
      { name: 'gemma3:12b', label: 'Gemma 3 12B（本地，多模态）' },
    ],
  },
];

/** 按 key 取预设（`presetKey` 由列表页空态引导传入） */
export function findProviderPreset(key?: null | string) {
  if (!key) {
    return undefined;
  }
  return PROVIDER_PRESETS.find((preset) => preset.key === key);
}

/** 自动填充过的字段值（用于判断"用户是否已手改"） */
export interface AutoFilled {
  displayName: string;
  modelKey: string;
}

/**
 * 上游模型名 → 合法 modelKey（`^[a-z0-9][a-z0-9_-]*$`，≤50）。
 * 仅做输入辅助：最终格式仍由表单规则与后端 `SysAiModel.ValidateModelKey` 把关。
 */
export function slugifyModelKey(name: string): string {
  return name
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, '-')
    .replace(/^[-_]+|[-_]+$/g, '')
    .slice(0, 50);
}

/**
 * 套用预设：**只改端点/模型名/供应商**，且不覆盖用户已手改的标识与展示名。
 *
 * - `modelKey` 为空，或仍等于上次自动生成值时才联动；
 * - `displayName` 同理；
 * - `timeoutSeconds` 只在预设给出且当前仍是默认 60 时改写。
 */
export function applyProviderPreset(
  current: Partial<AiModel>,
  preset: ProviderPreset,
  model: ProviderModelPreset,
  lastAuto: AutoFilled,
): { auto: AutoFilled; next: Partial<AiModel> } {
  const next: Partial<AiModel> = {
    ...current,
    baseUrl: preset.baseUrl,
    modelName: model.name,
    provider: preset.key,
  };

  if (model.supportsTools) {
    next.supportsTools = model.supportsTools;
  }
  if (preset.timeoutSeconds && (current.timeoutSeconds ?? 60) === 60) {
    next.timeoutSeconds = preset.timeoutSeconds;
  }

  const auto: AutoFilled = { displayName: '', modelKey: '' };
  if (!current.modelKey || current.modelKey === lastAuto.modelKey) {
    const generated = slugifyModelKey(model.name);
    next.modelKey = generated;
    auto.modelKey = generated;
  }
  if (!current.displayName || current.displayName === lastAuto.displayName) {
    const generated = `${preset.label} ${model.label}`;
    next.displayName = generated;
    auto.displayName = generated;
  }

  return { next, auto };
}

/** 端点是否缺少版本段（如漏写 /v1）：仅提示，不阻断保存（本地网关可能自定义路径） */
export function missingVersionSegment(baseUrl?: string): boolean {
  const value = (baseUrl ?? '').trim();
  if (!value) {
    return false;
  }
  if (/^https?:\/\/(localhost|127\.0\.0\.1|\[::1\])/i.test(value)) {
    return false;
  }
  return !/\/(v\d+[a-z0-9.-]*)$/i.test(value);
}
