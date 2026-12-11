import type { ModelOption, ModelPurpose, ModelSource } from './types';

import {
  aiKnowledgeEmbeddingModels,
  aiKnowledgeRerankModels,
  aiKnowledgeVisionModels,
} from '@/api/ai/knowledge';
import { aiModelList } from '@/api/ai/model';

type Translate = (key: string, params?: Record<string, unknown>) => string;

/** 各来源归一化前的原始模型（知识库域接口与通用清单的公共子集）。 */
interface RawModel {
  modelKey: string;
  displayName: string;
  /** 通用清单以 status 表达启停，这里统一映射为 enabled；缺省视为启用。 */
  enabled?: boolean;
  dimension?: null | number;
  modelType?: string;
  supportsVision?: string;
}

const SystemCacheTtl = 5000;

/** 通用模型清单缓存：Agent 的「对话 + 重排」两个下拉共用一次请求，避免重复拉取。 */
let systemCache: null | { at: number; promise: Promise<RawModel[]> } = null;

/** 清空缓存（模型增删改后需要即时刷新时调用）。 */
export function invalidateModelOptionsCache() {
  systemCache = null;
}

function fetchSystemRows(): Promise<RawModel[]> {
  const now = Date.now();
  if (systemCache && now - systemCache.at < SystemCacheTtl) {
    return systemCache.promise;
  }
  const promise = aiModelList({ pageNum: 1, pageSize: 200, status: '0' })
    .then((page) =>
      (page?.rows ?? []).map<RawModel>((item) => ({
        dimension: item.dimension ?? null,
        displayName: item.displayName,
        // 已按 status='0' 过滤启用项，这里不再区分启停
        enabled: true,
        modelKey: item.modelKey,
        modelType: item.modelType,
        supportsVision: item.supportsVision,
      })),
    )
    .catch((error) => {
      systemCache = null;
      throw error;
    });
  systemCache = { at: now, promise };
  return promise;
}

async function fetchRawModels(
  purpose: ModelPurpose,
  source: ModelSource,
): Promise<RawModel[]> {
  if (source === 'knowledge') {
    switch (purpose) {
      case 'Embedding': {
        return aiKnowledgeEmbeddingModels();
      }
      case 'Rerank': {
        return aiKnowledgeRerankModels();
      }
      case 'Vision': {
        return aiKnowledgeVisionModels();
      }
      default: {
        throw new Error(`知识库域不支持模型用途：${purpose}`);
      }
    }
  }

  const rows = await fetchSystemRows();
  switch (purpose) {
    case 'Chat': {
      // 存量记录可能未落 modelType，按 Chat 兜底
      return rows.filter(
        (item) => !item.modelType || item.modelType === 'Chat',
      );
    }
    case 'Embedding': {
      return rows.filter((item) => item.modelType === 'Embedding');
    }
    case 'Rerank': {
      return rows.filter((item) => item.modelType === 'Rerank');
    }
    case 'Vision': {
      return rows.filter(
        (item) => item.modelType === 'Chat' && item.supportsVision === 'Y',
      );
    }
    default: {
      return [];
    }
  }
}

function toOption(model: RawModel, t: Translate): ModelOption {
  const disabled = model.enabled === false;
  let label = `${model.displayName}（${model.modelKey}）`;
  if (disabled) {
    label += ` · ${t('pages.ai.common.modelDisabled')}`;
  }
  if (model.dimension) {
    label += ` · ${t('pages.ai.common.modelDimension', { count: model.dimension })}`;
  }
  return {
    dimension: model.dimension ?? null,
    disabled,
    label,
    value: model.modelKey,
  };
}

/** 按用途 + 来源加载并归一化模型选项。 */
export async function loadModelOptions(
  purpose: ModelPurpose,
  source: ModelSource,
  t: Translate,
): Promise<ModelOption[]> {
  const rows = await fetchRawModels(purpose, source);
  return rows.map((model) => toOption(model, t));
}
