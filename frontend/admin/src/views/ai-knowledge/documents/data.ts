import type {
  AiKnowledgeOcrMode,
  AiKnowledgeOpsStatus,
} from '@/api/ai/knowledge/model';

import { formatSize } from '../utils/helpers';

/** i18n 翻译函数签名，与 useI18n 返回的 t 兼容。 */
export type TranslateFn = (
  key: string,
  params?: Record<string, unknown>,
) => string;

/** 行内重跑档位：第二项为具体 OCR 档位，缺省表示「库默认」。 */
export const reprocessMenuKeys: [key: string, mode?: AiKnowledgeOcrMode][] = [
  ['opsOcrModeDefault'],
  ['basicReprocessAction', 'Basic'],
  ['enhancedReprocessAction', 'Enhanced'],
  ['visionReprocessAction', 'Vision'],
];

export interface StatusField {
  labelKey: string;
  value: string;
}

function boolLabel(
  value: boolean,
  enabledKey: string,
  disabledKey: string,
  t: TranslateFn,
): string {
  return value
    ? t(`pages.ai.knowledge.${enabledKey}`)
    : t(`pages.ai.knowledge.${disabledKey}`);
}

/**
 * 运行期诊断分组（启动期配置快照，只读）：把状态接口摊成三组字段，
 * 具体文案由调用方通过 t 翻译。
 */
export function resolveStatusGroups(
  snapshot: AiKnowledgeOpsStatus,
  t: TranslateFn,
): { fields: StatusField[]; groupKey: string }[] {
  return [
    {
      groupKey: 'opsGroupVectorStore',
      fields: [
        { labelKey: 'opsFieldProvider', value: snapshot.provider },
        {
          labelKey: 'opsFieldHealthy',
          value: boolLabel(
            snapshot.healthy,
            'opsValueHealthy',
            'opsValueUnhealthy',
            t,
          ),
        },
        {
          labelKey: 'opsFieldCollectionPrefix',
          value: snapshot.collectionPrefix,
        },
        {
          labelKey: 'opsFieldBuiltInMaxChunks',
          value: String(snapshot.builtInMaxChunks),
        },
        {
          labelKey: 'opsFieldBuiltInRiskLevel',
          value:
            snapshot.builtInMaxChunks > 0
              ? `${snapshot.builtInRiskLevel}（${snapshot.builtInMaxDocumentChunks}/${snapshot.builtInMaxChunks}）`
              : t('pages.ai.knowledge.opsValueDisabled'),
        },
      ],
    },
    {
      groupKey: 'opsGroupOcr',
      fields: [
        {
          labelKey: 'opsFieldEngineAvailable',
          value: boolLabel(
            snapshot.engineAvailable,
            'opsValueEnabled',
            'opsValueDisabled',
            t,
          ),
        },
        {
          labelKey: 'opsFieldEngineUnavailableReason',
          value: snapshot.engineUnavailableReason || '—',
        },
        {
          labelKey: 'opsFieldVisionEnabled',
          value: boolLabel(
            snapshot.visionEnabled,
            'opsValueEnabled',
            'opsValueDisabled',
            t,
          ),
        },
        {
          labelKey: 'opsFieldPdfOcrMaxPages',
          value: String(snapshot.pdfOcrMaxPages),
        },
        {
          labelKey: 'opsFieldPdfOcrBudgetSeconds',
          value: String(snapshot.pdfOcrBudgetSeconds),
        },
        {
          labelKey: 'opsFieldVisionMaxPages',
          value: String(snapshot.visionMaxPages),
        },
        {
          labelKey: 'opsFieldVisionBudgetSeconds',
          value: String(snapshot.visionBudgetSeconds),
        },
      ],
    },
    {
      groupKey: 'opsGroupIndexing',
      fields: [
        {
          labelKey: 'opsFieldMaxDocumentBytes',
          value: formatSize(snapshot.maxDocumentBytes),
        },
        {
          labelKey: 'opsFieldMaxDocumentChars',
          value: String(snapshot.maxDocumentChars),
        },
        {
          labelKey: 'opsFieldChunkingStrategy',
          value: snapshot.chunkingStrategy,
        },
        {
          labelKey: 'opsFieldChunkTargetChars',
          value: String(snapshot.chunkTargetChars),
        },
        {
          labelKey: 'opsFieldChunkTargetTokens',
          value: String(snapshot.chunkTargetTokens),
        },
        {
          labelKey: 'opsFieldEnhanceConcurrency',
          value: String(snapshot.enhanceConcurrency),
        },
        {
          labelKey: 'opsFieldVectorSyncMaxRetries',
          value: String(snapshot.vectorSyncMaxRetries),
        },
        {
          labelKey: 'opsFieldRetrievalTimeoutSeconds',
          value: String(snapshot.retrievalTimeoutSeconds),
        },
        {
          labelKey: 'opsFieldParseProfile',
          value: snapshot.parseProfile,
        },
        {
          labelKey: 'opsFieldMinerUAvailable',
          value: boolLabel(
            snapshot.minerUAvailable,
            'opsValueAvailable',
            'opsValueUnavailable',
            t,
          ),
        },
        {
          labelKey: 'opsFieldDoclingAvailable',
          value: boolLabel(
            snapshot.doclingAvailable,
            'opsValueAvailable',
            'opsValueUnavailable',
            t,
          ),
        },
        {
          labelKey: 'opsFieldLastFullRebuildAt',
          value: snapshot.lastFullRebuildAt || '—',
        },
      ],
    },
    {
      groupKey: 'opsGroupRetrieval',
      fields: [
        {
          labelKey: 'opsFieldCoarseTopK',
          value: String(snapshot.coarseTopK),
        },
        {
          labelKey: 'opsFieldMaxRetrievalCandidates',
          value: String(snapshot.maxRetrievalCandidates),
        },
        {
          labelKey: 'opsFieldMaxSearchResults',
          value: String(snapshot.maxSearchResults),
        },
        {
          labelKey: 'opsFieldAgenticRetrievalEnabled',
          value: boolLabel(
            snapshot.agenticRetrievalEnabled,
            'opsValueEnabled',
            'opsValueDisabled',
            t,
          ),
        },
        {
          labelKey: 'opsFieldAgenticMaxRounds',
          value: String(snapshot.agenticMaxRounds),
        },
        {
          labelKey: 'opsFieldClaimFilterEnabled',
          value: boolLabel(
            snapshot.claimFilterEnabled,
            'opsValueEnabled',
            'opsValueDisabled',
            t,
          ),
        },
      ],
    },
  ];
}
