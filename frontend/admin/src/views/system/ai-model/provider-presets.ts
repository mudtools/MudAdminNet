import type { AiModel } from '@/api/system/ai-model/model';

/**
 * 供应商预设：**纯前端静态输入辅助**，不落库、不建接口、不进字典。
 *
 * 维护约定：
 * 1. 只放**长期稳定**的通用模型名，不追新（新模型用户可手输）；
 * 2. 每个预设必须带 `docsUrl`，UI 显示"以官方文档为准"，避免预设过期后成为唯一事实来源；
 * 3. 每季度核对一次，端点变更以官方文档为准；发现失效直接删条目，不留历史。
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
    baseUrl: 'https://api.deepseek.com/v1',
    docsUrl: 'https://api-docs.deepseek.com/zh-cn/',
    requiresApiKey: true,
    models: [
      { name: 'deepseek-chat', label: 'DeepSeek Chat（通用对话）' },
      { name: 'deepseek-reasoner', label: 'DeepSeek Reasoner（推理）' },
    ],
  },
  {
    key: 'qwen',
    label: '通义千问（百炼）',
    baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
    docsUrl:
      'https://help.aliyun.com/zh/model-studio/developer-reference/compatibility-of-openai-with-dashscope',
    note: '端点必须带 compatible-mode 段（兼容模式），少了会 404',
    requiresApiKey: true,
    models: [
      { name: 'qwen-plus', label: 'Qwen Plus（均衡）' },
      { name: 'qwen-max', label: 'Qwen Max（效果优先）' },
      { name: 'qwen-turbo', label: 'Qwen Turbo（速度优先）' },
      { name: 'qwen-long', label: 'Qwen Long（长文本）' },
    ],
  },
  {
    key: 'zhipu',
    label: '智谱 GLM',
    baseUrl: 'https://open.bigmodel.cn/api/paas/v4',
    docsUrl: 'https://open.bigmodel.cn/dev/api',
    note: '版本段是 /v4，不是 /v1',
    requiresApiKey: true,
    models: [
      { name: 'glm-4-plus', label: 'GLM-4-Plus' },
      { name: 'glm-4-air', label: 'GLM-4-Air' },
      { name: 'glm-4-flash', label: 'GLM-4-Flash（免费档）' },
    ],
  },
  {
    key: 'moonshot',
    label: 'Moonshot Kimi',
    baseUrl: 'https://api.moonshot.cn/v1',
    docsUrl: 'https://platform.moonshot.cn/docs',
    requiresApiKey: true,
    models: [
      { name: 'moonshot-v1-8k', label: 'Moonshot v1 8K' },
      { name: 'moonshot-v1-32k', label: 'Moonshot v1 32K' },
      { name: 'kimi-latest', label: 'Kimi Latest' },
    ],
  },
  {
    key: 'siliconflow',
    label: '硅基流动',
    baseUrl: 'https://api.siliconflow.cn/v1',
    docsUrl: 'https://docs.siliconflow.cn/',
    note: '模型名含 /（厂商/模型），模型标识会自动转成连字符形式',
    requiresApiKey: true,
    models: [
      { name: 'deepseek-ai/DeepSeek-V3', label: 'DeepSeek V3' },
      { name: 'Qwen/Qwen2.5-72B-Instruct', label: 'Qwen2.5 72B Instruct' },
    ],
  },
  {
    key: 'volces',
    label: '火山方舟（豆包）',
    baseUrl: 'https://ark.cn-beijing.volces.com/api/v3',
    docsUrl: 'https://www.volcengine.com/docs/82379',
    note: '上游模型名多为**推理接入点 ID**（ep-xxxxxxxx），请按控制台创建的接入点填写，不要填模型家族名',
    requiresApiKey: true,
    models: [
      { name: 'ep-xxxxxxxx', label: '推理接入点（占位，按控制台填写）' },
    ],
  },
  {
    key: 'hunyuan',
    label: '腾讯混元',
    baseUrl: 'https://api.hunyuan.cloud.tencent.com/v1',
    docsUrl: 'https://cloud.tencent.com/document/product/1729',
    requiresApiKey: true,
    models: [
      { name: 'hunyuan-turbo', label: 'Hunyuan Turbo' },
      { name: 'hunyuan-pro', label: 'Hunyuan Pro' },
    ],
  },
  {
    key: 'qianfan',
    label: '百度千帆',
    baseUrl: 'https://qianfan.baidubce.com/v2',
    docsUrl: 'https://cloud.baidu.com/doc/qianfan-api/index.html',
    note: '版本段是 /v2；部分模型需先在控制台开通',
    requiresApiKey: true,
    models: [
      { name: 'ernie-4.0-8k', label: 'ERNIE 4.0 8K' },
      { name: 'ernie-speed-128k', label: 'ERNIE Speed 128K' },
    ],
  },
  {
    key: 'minimax',
    label: 'MiniMax',
    baseUrl: 'https://api.minimax.chat/v1',
    docsUrl: 'https://www.minimaxi.com/document',
    requiresApiKey: true,
    models: [{ name: 'abab6.5s-chat', label: 'abab6.5s-chat' }],
  },
  {
    key: 'stepfun',
    label: '阶跃星辰',
    baseUrl: 'https://api.stepfun.com/v1',
    docsUrl: 'https://platform.stepfun.com/docs',
    requiresApiKey: true,
    models: [{ name: 'step-1-8k', label: 'Step-1 8K' }],
  },
  {
    key: 'ollama',
    label: 'Ollama（本地）',
    baseUrl: 'http://localhost:11434/v1',
    docsUrl: 'https://github.com/ollama/ollama/blob/main/docs/openai.md',
    note: '本地推理不校验密钥：密钥可留空（仅本地/内网端点允许留空）',
    requiresApiKey: false,
    timeoutSeconds: 120,
    models: [
      { name: 'qwen2.5:7b', label: 'Qwen2.5 7B（本地）' },
      { name: 'llama3.1:8b', label: 'Llama 3.1 8B（本地）' },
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
