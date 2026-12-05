import type { AiModel } from '@/api/ai/model/model';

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
  /** 下拉展示名的 i18n key */
  labelKey: string;
  /** 该模型是否支持工具调用（缺省沿用表单当前值） */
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
  models: ProviderModelPreset[];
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
      {
        name: 'deepseek-v4-pro',
        labelKey: 'pages.ai.model.providers.deepseek.models.v4Pro',
      },
      {
        name: 'deepseek-flash',
        labelKey: 'pages.ai.model.providers.deepseek.models.flash',
      },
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
      {
        name: 'qwen4-max',
        labelKey: 'pages.ai.model.providers.qwen.models.qwen4Max',
      },
      {
        name: 'qwen3.7-plus',
        labelKey: 'pages.ai.model.providers.qwen.models.qwen37Plus',
      },
      {
        name: 'qwen3.8-flash',
        labelKey: 'pages.ai.model.providers.qwen.models.qwen38Flash',
      },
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
      {
        name: 'glm-5.3',
        labelKey: 'pages.ai.model.providers.zhipu.models.glm53',
      },
      {
        name: 'glm-5.3-flash',
        labelKey: 'pages.ai.model.providers.zhipu.models.glm53Flash',
      },
      {
        name: 'glm-4.7-flash',
        labelKey: 'pages.ai.model.providers.zhipu.models.glm47Flash',
      },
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
      {
        name: 'kimi-k3.1-pro',
        labelKey: 'pages.ai.model.providers.moonshot.models.kimiK31Pro',
      },
      {
        name: 'kimi-k3.1-pro-highspeed',
        labelKey:
          'pages.ai.model.providers.moonshot.models.kimiK31ProHighspeed',
      },
      {
        name: 'kimi-k3',
        labelKey: 'pages.ai.model.providers.moonshot.models.kimiK3',
      },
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
      {
        name: 'deepseek-ai/DeepSeek-V4-Pro',
        labelKey: 'pages.ai.model.providers.siliconflow.models.deepseekV4Pro',
      },
      {
        name: 'Qwen/Qwen3-VL-32B-Instruct',
        labelKey: 'pages.ai.model.providers.siliconflow.models.qwen3Vl32b',
      },
      {
        name: 'zai/GLM-5.3',
        labelKey: 'pages.ai.model.providers.siliconflow.models.glm53',
      },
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
      {
        name: 'doubao-seed-2-1-pro-260915',
        labelKey: 'pages.ai.model.providers.volces.models.doubaoSeed21Pro',
      },
      {
        name: 'doubao-seed-2-1-lite-260915',
        labelKey: 'pages.ai.model.providers.volces.models.doubaoSeed21Lite',
      },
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
      {
        name: 'hy4',
        labelKey: 'pages.ai.model.providers.hunyuan.models.hy4',
      },
      {
        name: 'hy4-flash',
        labelKey: 'pages.ai.model.providers.hunyuan.models.hy4Flash',
      },
      {
        name: 'hy3',
        labelKey: 'pages.ai.model.providers.hunyuan.models.hy3',
      },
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
      {
        name: 'ernie-5.1',
        labelKey: 'pages.ai.model.providers.qianfan.models.ernie51',
      },
      {
        name: 'ernie-5.5-flash-preview',
        labelKey: 'pages.ai.model.providers.qianfan.models.ernie55FlashPreview',
      },
      {
        name: 'deepseek-v4-pro',
        labelKey: 'pages.ai.model.providers.qianfan.models.deepseekV4ProHosted',
      },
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
      {
        name: 'MiniMax-M3',
        labelKey: 'pages.ai.model.providers.minimax.models.minimaxM3',
      },
      {
        name: 'MiniMax-M3.1-Flash',
        labelKey: 'pages.ai.model.providers.minimax.models.minimaxM31Flash',
      },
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
      {
        name: 'Ling-3.2-flash',
        labelKey: 'pages.ai.model.providers.antling.models.ling32Flash',
      },
      {
        name: 'Ling-3.1-flash',
        labelKey: 'pages.ai.model.providers.antling.models.ling31Flash',
      },
      {
        name: 'Ling-3.0-flash-VL',
        labelKey: 'pages.ai.model.providers.antling.models.ling30FlashVl',
      },
      {
        name: 'Ling-3.0-flash',
        labelKey: 'pages.ai.model.providers.antling.models.ling30Flash',
      },
      {
        name: 'Ling-3.0-tiny',
        labelKey: 'pages.ai.model.providers.antling.models.ling30Tiny',
      },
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
      {
        name: 'step-5-preview',
        labelKey: 'pages.ai.model.providers.stepfun.models.step5Preview',
      },
      {
        name: 'step-3.7-flash',
        labelKey: 'pages.ai.model.providers.stepfun.models.step37Flash',
      },
      {
        name: 'step-3.5-flash',
        labelKey: 'pages.ai.model.providers.stepfun.models.step35Flash',
      },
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
      {
        name: 'qwen3:8b',
        labelKey: 'pages.ai.model.providers.ollama.models.qwen3_8b',
      },
      {
        name: 'gpt-oss:20b',
        labelKey: 'pages.ai.model.providers.ollama.models.gptOss20b',
      },
      {
        name: 'gemma3:12b',
        labelKey: 'pages.ai.model.providers.ollama.models.gemma3_12b',
      },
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
  translate: (key: string) => string = (key) => key,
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
