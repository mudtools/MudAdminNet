import type {
  AiModel,
  AiModelType,
  AiProviderModelPreset,
} from '@/api/ai/model/model';

/**
 * 供应商展示元数据 + 模板聚合辅助。
 *
 * **模板数据（模型清单/端点/文档）唯一真源是后端 `GET /ai/model/presets`**
 * （表 `sys_ai_provider_model_preset`）；本文件只保留后端没有的展示信息
 * （厂商名/图标/特殊说明 i18n key）与套用逻辑，不再复制一份静态模型清单。
 *
 * 维护约定：
 * 1. 只放**长期稳定**的通用模型名，不追新（新模型用户可手输）；
 * 2. 每个供应商的展示元数据必须给出 `labelKey` 与 `icon`；图标走离线打包，
 *    名称需真实存在于本地图标集，否则界面只渲染空白；
 * 3. 上游模型下线很快，套用后请先点「测试连接」确认可用；发现失效由后端目录删条目。
 */

/** 单个上游模型（由后端预设行聚合而来） */
export interface ProviderModelPreset {
  /** 上游模型名（传给 OpenAI 兼容端点的 model 参数） */
  name: string;
  /** 用途：模板与表单的「模型类型」联动，避免对话模型被套进向量/重排配置 */
  modelType: AiModelType;
  /** Embedding 输出维度（必须与上游返回一致；其它类型不得填写） */
  dimension?: number;
  /** 该模型是否支持工具调用（仅 Chat 允许，缺省沿用表单当前值） */
  supportsTools?: 'N' | 'Y';
}

/** 单个供应商预设（聚合后的面板/套用视图） */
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
  /** OpenAI 兼容根地址（含版本段；取自该供应商的预设行，可空表示由用户填写） */
  baseUrl?: string;
  /** 官方文档（用户可自行核对） */
  docsUrl?: string;
  /** 特殊说明的 i18n key：如“模型名需填推理接入点 ID” */
  descriptionKey?: string;
  /** 建议超时（秒），缺省不动表单值 */
  timeoutSeconds?: number;
  /** 该供应商提供的全部用途模型（同一供应商可同时提供 Chat/Embedding/Rerank） */
  models: ProviderModelPreset[];
}

/** 供应商展示元数据（后端目录只给 provider 标识，厂商名/图标在前端维护） */
interface ProviderMeta {
  key: string;
  labelKey: string;
  icon: string;
  descriptionKey?: string;
  timeoutSeconds?: number;
}

const PROVIDER_META: readonly ProviderMeta[] = [
  {
    key: 'openai',
    labelKey: 'pages.ai.model.providers.openai.label',
    icon: 'simple-icons:openai',
    descriptionKey: 'pages.ai.model.providers.openai.description',
  },
  {
    key: 'deepseek',
    labelKey: 'pages.ai.model.providers.deepseek.label',
    icon: 'simple-icons:deepseek',
    descriptionKey: 'pages.ai.model.providers.deepseek.description',
  },
  {
    key: 'qwen',
    labelKey: 'pages.ai.model.providers.qwen.label',
    icon: 'simple-icons:qwen',
    descriptionKey: 'pages.ai.model.providers.qwen.description',
  },
  {
    key: 'zhipu',
    labelKey: 'pages.ai.model.providers.zhipu.label',
    icon: 'ri:zhipu-ai-fill',
    descriptionKey: 'pages.ai.model.providers.zhipu.description',
  },
  {
    key: 'moonshot',
    labelKey: 'pages.ai.model.providers.moonshot.label',
    icon: 'simple-icons:kimi',
    descriptionKey: 'pages.ai.model.providers.moonshot.description',
  },
  {
    // 无官方品牌图标，用语义图标兜底
    key: 'siliconflow',
    labelKey: 'pages.ai.model.providers.siliconflow.label',
    icon: 'lucide:cpu',
    descriptionKey: 'pages.ai.model.providers.siliconflow.description',
  },
  {
    key: 'volces',
    labelKey: 'pages.ai.model.providers.volces.label',
    icon: 'simple-icons:bytedance',
    descriptionKey: 'pages.ai.model.providers.volces.description',
  },
  {
    key: 'hunyuan',
    labelKey: 'pages.ai.model.providers.hunyuan.label',
    icon: 'simple-icons:tencentqq',
    descriptionKey: 'pages.ai.model.providers.hunyuan.description',
  },
  {
    key: 'qianfan',
    labelKey: 'pages.ai.model.providers.qianfan.label',
    icon: 'simple-icons:baidu',
    descriptionKey: 'pages.ai.model.providers.qianfan.description',
  },
  {
    key: 'minimax',
    labelKey: 'pages.ai.model.providers.minimax.label',
    icon: 'simple-icons:minimax',
    descriptionKey: 'pages.ai.model.providers.minimax.description',
  },
  {
    key: 'antling',
    labelKey: 'pages.ai.model.providers.antling.label',
    icon: 'simple-icons:alipay',
    descriptionKey: 'pages.ai.model.providers.antling.description',
  },
  {
    // 无官方品牌图标，用语义图标兜底
    key: 'stepfun',
    labelKey: 'pages.ai.model.providers.stepfun.label',
    icon: 'lucide:sparkles',
  },
  {
    key: 'ollama',
    labelKey: 'pages.ai.model.providers.ollama.label',
    icon: 'simple-icons:ollama',
    descriptionKey: 'pages.ai.model.providers.ollama.description',
    timeoutSeconds: 120,
  },
];

/** 按 provider 取展示元数据（未知供应商标识返回 undefined，UI 用语义图标兜底） */
export function findProviderMeta(
  key?: null | string,
): ProviderMeta | undefined {
  if (!key) {
    return undefined;
  }
  return PROVIDER_META.find((meta) => meta.key === key);
}

/** 全部已知供应商标识（表单手填下拉也只列这些厂商） */
export const PROVIDER_KEYS: readonly string[] = PROVIDER_META.map(
  (meta) => meta.key,
);

/**
 * 把后端预设行聚合成面板可用的供应商预设：
 * - 按 `sort` 升序、同供应商内保持后端顺序；
 * - `baseUrl`/`docsUrl` 取组内首个非空值（同供应商各行一致，缺失表示由用户填写）；
 * - 模型行剔除空模型名，用途非法的行直接忽略（后端实体已约束，这里只做防御）。
 */
export function groupProviderPresets(
  rows: readonly AiProviderModelPreset[],
): ProviderPreset[] {
  const groups = new Map<string, AiProviderModelPreset[]>();
  for (const row of [...rows].sort((a, b) => (a.sort ?? 0) - (b.sort ?? 0))) {
    const provider = (row.provider ?? '').trim();
    const modelName = (row.modelName ?? '').trim();
    const modelType = row.modelType;
    if (
      !provider ||
      !modelName ||
      !['Chat', 'Embedding', 'Rerank'].includes(modelType)
    ) {
      continue;
    }
    const list = groups.get(provider);
    if (list) {
      list.push(row);
    } else {
      groups.set(provider, [row]);
    }
  }

  const result: ProviderPreset[] = [];
  for (const [provider, items] of groups) {
    const meta = findProviderMeta(provider);
    const first = items[0];
    result.push({
      key: provider,
      labelKey: meta?.labelKey ?? provider,
      icon: meta?.icon ?? 'lucide:box',
      ...(first?.baseUrl ? { baseUrl: first.baseUrl } : {}),
      ...(first?.docsUrl ? { docsUrl: first.docsUrl } : {}),
      ...(meta?.descriptionKey ? { descriptionKey: meta.descriptionKey } : {}),
      ...(meta?.timeoutSeconds ? { timeoutSeconds: meta.timeoutSeconds } : {}),
      models: items.map((item) => ({
        name: item.modelName.trim(),
        modelType: item.modelType as AiModelType,
        ...(item.dimension ? { dimension: item.dimension } : {}),
        ...(item.supportsTools ? { supportsTools: 'Y' as const } : {}),
      })),
    });
  }
  return result;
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
 * - `baseUrl` 只在该模板给出了端点时写入，否则保留用户已填值；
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
    baseUrl: preset.baseUrl || current.baseUrl || '',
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
    next.fallbackChain = [];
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
    const generated = `${translate(preset.labelKey)} ${model.name}`;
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
