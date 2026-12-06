import type { AiModel, AiModelType } from '@/api/ai/model/model';

/**
 * 供应商预设：**纯前端静态输入辅助**，不落库、不建接口、不进字典。
 *
 * 维护约定：
 * 1. 只放**长期稳定**的通用模型名，不追新（新模型用户可手输）；
 * 2. 每个预设必须带 `docsUrl`，UI 显示"以官方文档为准"，避免预设过期后成为唯一事实来源；
 * 3. 每季度核对一次，端点变更以官方文档为准；发现失效直接删条目，不留历史；
 * 4. 每个模型必须声明 `modelType`：Embedding 必须带正整数 `dimension`，Rerank 不得带维度，
 *    只有 Chat 可声明 `supportsTools`。约束由 `__tests__/provider-presets.test.ts` 守住。
 *
 * 最后核对：2026-12-05（各厂商官方文档）。上游模型下线很快，套用后请先点「测试连接」确认可用。
 *
 * 预设只决定"填什么"，不决定"允许什么"：套用后每个字段仍可手改，后端也不对 provider 做强枚举校验。
 */

/** 单个上游模型 */
export interface ProviderModelPreset {
  /** 上游模型名（传给 OpenAI 兼容端点的 model 参数） */
  name: string;
  /** 下拉展示名的 i18n key */
  labelKey: string;
  /** 用途：模板与表单的「模型类型」联动，避免对话模型被套进向量/重排配置 */
  modelType: AiModelType;
  /** Embedding 输出维度（必须与上游返回一致；其它类型不得填写） */
  dimension?: number;
  /** 该模型是否支持工具调用（仅 Chat 允许，缺省沿用表单当前值） */
  supportsTools?: 'N' | 'Y';
}

/** 单个供应商预设 */
export interface ProviderPreset {
  /** provider 字段值（仅展示与统计，后端不做分支） */
  key: string;
  /** 厂商名称的 i18n key */
  labelKey: string;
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
  /** 特殊说明的 i18n key：如"模型名需填推理接入点 ID" */
  descriptionKey?: string;
  /** 是否必须密钥（本地推理为 false） */
  requiresApiKey: boolean;
  /** 建议超时（秒），缺省不动表单值 */
  timeoutSeconds?: number;
  /** 该供应商提供的全部用途模型（同一供应商可同时提供 Chat/Embedding/Rerank） */
  models: ProviderModelPreset[];
}

/** 构造对话模型预设（13 家供应商的首批模板都是 Chat，显式收口避免漏标类型） */
function chat(
  name: string,
  labelKey: string,
  supportsTools?: 'N' | 'Y',
): ProviderModelPreset {
  return {
    name,
    labelKey,
    modelType: 'Chat',
    ...(supportsTools ? { supportsTools } : {}),
  };
}

/** 构造向量模型预设：维度是必填项，套用后直接写入表单 */
function embedding(
  name: string,
  labelKey: string,
  dimension: number,
): ProviderModelPreset {
  return { name, labelKey, modelType: 'Embedding', dimension };
}

/** 构造重排模型预设：不带维度，端点由后端自动补 /rerank */
function rerank(name: string, labelKey: string): ProviderModelPreset {
  return { name, labelKey, modelType: 'Rerank' };
}

export const PROVIDER_PRESETS: ProviderPreset[] = [
  {
    key: 'deepseek',
    labelKey: 'pages.ai.model.providers.deepseek.label',
    icon: 'simple-icons:deepseek',
    baseUrl: 'https://api.deepseek.com/v1',
    docsUrl: 'https://api-docs.deepseek.com/zh-cn/quick_start/pricing',
    descriptionKey: 'pages.ai.model.providers.deepseek.description',
    requiresApiKey: true,
    models: [
      chat('deepseek-v4-pro', 'pages.ai.model.providers.deepseek.models.v4Pro'),
      chat('deepseek-flash', 'pages.ai.model.providers.deepseek.models.flash'),
    ],
  },
  {
    key: 'qwen',
    labelKey: 'pages.ai.model.providers.qwen.label',
    icon: 'simple-icons:qwen',
    baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
    docsUrl: 'https://help.aliyun.com/zh/model-studio/core-concepts',
    descriptionKey: 'pages.ai.model.providers.qwen.description',
    requiresApiKey: true,
    models: [
      chat('qwen4-max', 'pages.ai.model.providers.qwen.models.qwen4Max'),
      chat('qwen3.7-plus', 'pages.ai.model.providers.qwen.models.qwen37Plus'),
      chat('qwen3.8-flash', 'pages.ai.model.providers.qwen.models.qwen38Flash'),
      embedding(
        'text-embedding-v4',
        'pages.ai.model.providers.qwen.models.textEmbeddingV4',
        1024,
      ),
      embedding(
        'text-embedding-v3',
        'pages.ai.model.providers.qwen.models.textEmbeddingV3',
        1024,
      ),
    ],
  },
  {
    key: 'zhipu',
    labelKey: 'pages.ai.model.providers.zhipu.label',
    icon: 'ri:zhipu-ai-fill',
    baseUrl: 'https://open.bigmodel.cn/api/paas/v4',
    docsUrl: 'https://docs.bigmodel.cn/cn/guide/start/model-overview',
    descriptionKey: 'pages.ai.model.providers.zhipu.description',
    requiresApiKey: true,
    models: [
      chat('glm-5.3', 'pages.ai.model.providers.zhipu.models.glm53'),
      chat('glm-5.3-flash', 'pages.ai.model.providers.zhipu.models.glm53Flash'),
      chat('glm-4.7-flash', 'pages.ai.model.providers.zhipu.models.glm47Flash'),
      embedding(
        'embedding-3',
        'pages.ai.model.providers.zhipu.models.embedding3',
        2048,
      ),
      rerank('rerank', 'pages.ai.model.providers.zhipu.models.rerank'),
    ],
  },
  {
    key: 'moonshot',
    labelKey: 'pages.ai.model.providers.moonshot.label',
    icon: 'simple-icons:kimi',
    baseUrl: 'https://api.moonshot.cn/v1',
    docsUrl: 'https://platform.kimi.com/docs',
    descriptionKey: 'pages.ai.model.providers.moonshot.description',
    requiresApiKey: true,
    models: [
      chat(
        'kimi-k3.1-pro',
        'pages.ai.model.providers.moonshot.models.kimiK31Pro',
      ),
      chat(
        'kimi-k3.1-pro-highspeed',
        'pages.ai.model.providers.moonshot.models.kimiK31ProHighspeed',
      ),
      chat('kimi-k3', 'pages.ai.model.providers.moonshot.models.kimiK3'),
    ],
  },
  {
    key: 'siliconflow',
    labelKey: 'pages.ai.model.providers.siliconflow.label',
    // 无官方品牌图标，用语义图标兜底
    icon: 'lucide:cpu',
    baseUrl: 'https://api.siliconflow.cn/v1',
    docsUrl: 'https://docs.siliconflow.cn/',
    descriptionKey: 'pages.ai.model.providers.siliconflow.description',
    requiresApiKey: true,
    models: [
      chat(
        'deepseek-ai/DeepSeek-V4-Pro',
        'pages.ai.model.providers.siliconflow.models.deepseekV4Pro',
      ),
      chat(
        'Qwen/Qwen3-VL-32B-Instruct',
        'pages.ai.model.providers.siliconflow.models.qwen3Vl32b',
      ),
      chat('zai/GLM-5.3', 'pages.ai.model.providers.siliconflow.models.glm53'),
      embedding(
        'BAAI/bge-m3',
        'pages.ai.model.providers.siliconflow.models.bgeM3',
        1024,
      ),
      rerank(
        'BAAI/bge-reranker-v2-m3',
        'pages.ai.model.providers.siliconflow.models.bgeRerankerV2M3',
      ),
    ],
  },
  {
    key: 'volces',
    labelKey: 'pages.ai.model.providers.volces.label',
    icon: 'simple-icons:bytedance',
    baseUrl: 'https://ark.cn-beijing.volces.com/api/v3',
    docsUrl: 'https://www.volcengine.com/docs/82379',
    descriptionKey: 'pages.ai.model.providers.volces.description',
    requiresApiKey: true,
    models: [
      chat(
        'doubao-seed-2-1-pro-260915',
        'pages.ai.model.providers.volces.models.doubaoSeed21Pro',
      ),
      chat(
        'doubao-seed-2-1-lite-260915',
        'pages.ai.model.providers.volces.models.doubaoSeed21Lite',
      ),
    ],
  },
  {
    key: 'hunyuan',
    labelKey: 'pages.ai.model.providers.hunyuan.label',
    icon: 'simple-icons:tencentqq',
    baseUrl: 'https://tokenhub.tencentmaas.com/v1',
    docsUrl: 'https://cloud.tencent.com/document/product/1823/130079',
    descriptionKey: 'pages.ai.model.providers.hunyuan.description',
    requiresApiKey: true,
    models: [
      chat('hy4', 'pages.ai.model.providers.hunyuan.models.hy4'),
      chat('hy4-flash', 'pages.ai.model.providers.hunyuan.models.hy4Flash'),
      chat('hy3', 'pages.ai.model.providers.hunyuan.models.hy3'),
    ],
  },
  {
    key: 'qianfan',
    labelKey: 'pages.ai.model.providers.qianfan.label',
    icon: 'simple-icons:baidu',
    baseUrl: 'https://qianfan.baidubce.com/v2',
    docsUrl: 'https://cloud.baidu.com/doc/qianfan-docs/s/7m95lyy43',
    descriptionKey: 'pages.ai.model.providers.qianfan.description',
    requiresApiKey: true,
    models: [
      chat('ernie-5.1', 'pages.ai.model.providers.qianfan.models.ernie51'),
      chat(
        'ernie-5.5-flash-preview',
        'pages.ai.model.providers.qianfan.models.ernie55FlashPreview',
      ),
      chat(
        'deepseek-v4-pro',
        'pages.ai.model.providers.qianfan.models.deepseekV4ProHosted',
      ),
    ],
  },
  {
    key: 'minimax',
    labelKey: 'pages.ai.model.providers.minimax.label',
    icon: 'simple-icons:minimax',
    baseUrl: 'https://api.minimaxi.com/v1',
    docsUrl: 'https://platform.minimaxi.com/document',
    descriptionKey: 'pages.ai.model.providers.minimax.description',
    requiresApiKey: true,
    models: [
      chat('MiniMax-M3', 'pages.ai.model.providers.minimax.models.minimaxM3'),
      chat(
        'MiniMax-M3.1-Flash',
        'pages.ai.model.providers.minimax.models.minimaxM31Flash',
      ),
    ],
  },
  {
    key: 'antling',
    labelKey: 'pages.ai.model.providers.antling.label',
    icon: 'simple-icons:alipay',
    baseUrl: 'https://api.ant-ling.com/v1',
    docsUrl: 'https://developer.ant-ling.com/zh-CN/docs',
    descriptionKey: 'pages.ai.model.providers.antling.description',
    requiresApiKey: true,
    models: [
      chat(
        'Ling-3.2-flash',
        'pages.ai.model.providers.antling.models.ling32Flash',
      ),
      chat(
        'Ling-3.1-flash',
        'pages.ai.model.providers.antling.models.ling31Flash',
      ),
      chat(
        'Ling-3.0-flash-VL',
        'pages.ai.model.providers.antling.models.ling30FlashVl',
      ),
      chat(
        'Ling-3.0-flash',
        'pages.ai.model.providers.antling.models.ling30Flash',
      ),
      chat(
        'Ling-3.0-tiny',
        'pages.ai.model.providers.antling.models.ling30Tiny',
      ),
    ],
  },
  {
    key: 'stepfun',
    labelKey: 'pages.ai.model.providers.stepfun.label',
    // 无官方品牌图标，用语义图标兜底
    icon: 'lucide:sparkles',
    baseUrl: 'https://api.stepfun.com/v1',
    docsUrl: 'https://platform.stepfun.com/docs/zh/guides/developer/openai',
    requiresApiKey: true,
    models: [
      chat(
        'step-5-preview',
        'pages.ai.model.providers.stepfun.models.step5Preview',
      ),
      chat(
        'step-3.7-flash',
        'pages.ai.model.providers.stepfun.models.step37Flash',
      ),
      chat(
        'step-3.5-flash',
        'pages.ai.model.providers.stepfun.models.step35Flash',
      ),
    ],
  },
  {
    key: 'ollama',
    labelKey: 'pages.ai.model.providers.ollama.label',
    icon: 'simple-icons:ollama',
    baseUrl: 'http://localhost:11434/v1',
    docsUrl: 'https://github.com/ollama/ollama/blob/main/docs/openai.md',
    descriptionKey: 'pages.ai.model.providers.ollama.description',
    requiresApiKey: false,
    timeoutSeconds: 120,
    models: [
      chat('qwen3:8b', 'pages.ai.model.providers.ollama.models.qwen3_8b'),
      chat('gpt-oss:20b', 'pages.ai.model.providers.ollama.models.gptOss20b'),
      chat('gemma3:12b', 'pages.ai.model.providers.ollama.models.gemma3_12b'),
      embedding(
        'nomic-embed-text',
        'pages.ai.model.providers.ollama.models.nomicEmbedText',
        768,
      ),
      embedding('bge-m3', 'pages.ai.model.providers.ollama.models.bgeM3', 1024),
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

/** 取某用途下的模板（模板区按用途过滤的唯一入口） */
export function presetModelsOfType(
  preset: ProviderPreset | undefined,
  modelType: AiModelType,
): ProviderModelPreset[] {
  return (preset?.models ?? []).filter(
    (model) => model.modelType === modelType,
  );
}

/** 是否至少有一个用途模板（决定供应商下拉是否可选） */
export function hasPresetForType(
  preset: ProviderPreset,
  modelType: AiModelType,
): boolean {
  return presetModelsOfType(preset, modelType).length > 0;
}

/** 自动填充过的字段值（用于判断"用户是否已手改"） */
export interface AutoFilled {
  displayName: string;
  modelKey: string;
  /** 模板写入的上游模型名：切换用途时据此判断是否需要清空 */
  modelName: string;
}

/**
 * 上游模型名 → 易读的 modelKey（小写、非法字符转连字符，≤50）。
 * 仅做输入辅助：标识本身不再限制字符集，最终由后端 `SysAiModel.ValidateModelKey` 把关（只拦空白/控制字符）。
 */
export function slugifyModelKey(name: string): string {
  return name
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, '-')
    .replace(/^[-_]+|[-_]+$/g, '')
    .slice(0, 50);
}

/**
 * 套用预设：**同步用途，只改端点/模型名/供应商与类型参数**，且不覆盖用户已手改的标识与展示名。
 *
 * - `modelType` 随模板切换；Embedding 写入维度、Rerank 清空维度；
 * - 非 Chat 模板清空采样参数/工具位/视觉位/降级链（调用方随后仍应走 `normalizeAiModelFormValues` 兜底）；
 * - `modelKey` 为空，或仍等于上次自动生成值时才联动；
 * - `displayName` 同理；
 * - `timeoutSeconds` 只在预设给出且当前仍是默认 60 时改写。
 */
export function applyProviderPreset(
  current: Partial<AiModel>,
  preset: ProviderPreset,
  model: ProviderModelPreset,
  lastAuto: AutoFilled,
  translate: (key: string) => string = (key) => key,
): { auto: AutoFilled; next: Partial<AiModel> } {
  const next: Partial<AiModel> = {
    ...current,
    baseUrl: preset.baseUrl,
    modelName: model.name,
    modelType: model.modelType,
    provider: preset.key,
  };

  if (model.modelType === 'Chat') {
    // 从向量/重排模板切回对话模板时，维度必须清掉（后端只允许 Embedding 配维度）
    next.dimension = null;
    if (model.supportsTools) {
      next.supportsTools = model.supportsTools;
    }
  } else {
    next.dimension =
      model.modelType === 'Embedding' ? (model.dimension ?? null) : null;
    next.fallbackModelKey = null;
    next.maxOutputTokens = null;
    next.supportsTools = 'N';
    next.supportsVision = 'N';
    next.systemPrompt = '';
    next.temperature = null;
    next.topP = null;
  }

  if (preset.timeoutSeconds && (current.timeoutSeconds ?? 60) === 60) {
    next.timeoutSeconds = preset.timeoutSeconds;
  }

  const auto: AutoFilled = {
    displayName: '',
    modelKey: '',
    modelName: model.name,
  };
  if (!current.modelKey || current.modelKey === lastAuto.modelKey) {
    const generated = slugifyModelKey(model.name);
    next.modelKey = generated;
    auto.modelKey = generated;
  }
  if (!current.displayName || current.displayName === lastAuto.displayName) {
    const generated = `${translate(preset.labelKey)} ${translate(model.labelKey)}`;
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

/** Rerank 的最终请求地址（与后端 `OpenAiRerankClient.BuildEndpoint` 同口径：缺省补 /rerank） */
export function rerankEndpoint(baseUrl?: string): string {
  const value = (baseUrl ?? '').trim().replace(/\/+$/, '');
  if (!value) {
    return '';
  }
  return /\/rerank$/i.test(value) ? value : `${value}/rerank`;
}
