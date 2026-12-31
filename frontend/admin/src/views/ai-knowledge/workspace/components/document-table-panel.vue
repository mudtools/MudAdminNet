<script setup lang="ts">
import type { AiKnowledgeDocument } from '@/api/ai/knowledge/model';

import { h } from 'vue';

import { dictLabel, getDictOptions } from '@/utils/dict';
import {
  ClearOutlined,
  EyeOutlined,
  MoreOutlined,
  PlusOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { Button, Dropdown, Progress, Space, Tag, Tooltip } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { documentSourceOf, formatSize } from '../../utils/helpers';
import { useDocumentsPanelContext } from '../composables/documents-panel-context';

// 仅渲染表格与单元格插槽：数据/权限/动作全部来自面板上下文
const ctx = useDocumentsPanelContext();

const ocrModeOptions = getDictOptions(DictEnum.AI_KNOWLEDGE_OCR_MODE);

/** 解析档位展示名：缺省（Default / 未指定）回落到库级默认 Enhanced */
function ocrModeLabel(mode?: null | string): string {
  return dictLabel(
    ocrModeOptions,
    !mode || mode === 'Default' ? 'Enhanced' : mode,
  );
}

/** 首个低置信页：供列表标签直接定位校对起点 */
function firstLowConfidencePage(row: AiKnowledgeDocument) {
  const pages = row.lowConfidencePages?.split(',').map(Number).filter(Boolean);
  return pages && pages.length > 0 ? pages[0] : undefined;
}

/** 校对状态徽章：同步失败 / 更新中 / 已生效 / 草稿未发布 */
function proofreadStatusOf(row: AiKnowledgeDocument) {
  if (row.proofreadSyncStatus === 'failed') {
    return {
      className: 'text-red-500',
      key: 'pages.ai.knowledge.proofread.statusFailed',
    };
  }
  if (
    row.hasActiveProofread ||
    row.proofreadSyncStatus === 'pending' ||
    row.proofreadSyncStatus === 'processing' ||
    row.proofreadSyncStatus === 'syncing'
  ) {
    return {
      className: 'text-blue-500',
      key: 'pages.ai.knowledge.proofread.statusUpdating',
    };
  }
  if (row.proofreadStatus === 'active') {
    return {
      className: 'text-emerald-600',
      key: 'pages.ai.knowledge.proofread.statusActive',
    };
  }
  if (row.proofreadStatus === 'draft') {
    return {
      className: 'text-orange-500',
      key: 'pages.ai.knowledge.proofread.statusDraft',
    };
  }
  return null;
}
</script>

<template>
  <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
    <VxeGrid
      :ref="ctx.bindTable"
      v-bind="ctx.gridOptions"
      class="pt-0 pb-2"
      @checkbox-all="ctx.handleSelectionChange"
      @checkbox-change="ctx.handleSelectionChange"
      @page-change="ctx.handlePageChange"
    >
      <template #toolbar-left>
        <div class="flex items-center gap-2">
          <span class="text-[16px] font-medium">
            {{ $t('pages.ai.knowledge.documentsListTitle') }}
          </span>
          <span
            v-if="ctx.selectedRows.length > 0"
            class="text-muted-foreground text-xs"
          >
            {{
              $t('pages.ai.knowledge.batchSelected', {
                count: ctx.selectedRows.length,
              })
            }}
          </span>
        </div>
      </template>
      <template #fileName="{ row }">
        <!--
          行高由表格 `showOverflow` 固定，单元格只能占两行：
          第一行文件名，第二行「失败原因 / 代次 + OCR 标记」。
          文档编号已单独成列；增强说明、元数据等长文本收进悬停提示，避免第三行被行底裁掉。
        -->
        <div class="flex min-w-0 flex-col gap-0.5 leading-tight">
          <div
            class="truncate font-medium"
            :title="ctx.presenters.fileNameTip(row)"
          >
            {{ row.fileName }}
          </div>
          <div class="flex min-w-0 items-center gap-1.5 text-xs">
            <Tooltip
              v-if="ctx.presenters.documentError(row)"
              :title="ctx.presenters.documentError(row)"
            >
              <span class="min-w-0 truncate text-red-500">
                {{ ctx.presenters.documentError(row) }}
              </span>
            </Tooltip>
            <span v-else class="text-muted-foreground min-w-0 truncate">
              {{
                $t('pages.ai.knowledge.generationLabel', {
                  generation: row.indexGeneration,
                })
              }}
            </span>
            <Tooltip
              :title="
                $t('pages.ai.knowledge.ocrModeTip', {
                  mode: ocrModeLabel(row.ocrMode),
                })
              "
            >
              <span class="text-muted-foreground shrink-0 text-[11px]">
                {{ ocrModeLabel(row.ocrMode) }}
              </span>
            </Tooltip>
            <Tooltip
              v-if="row.ocrApplied && row.ocrPages"
              :title="
                $t('pages.ai.knowledge.ocrPagesTip', {
                  pages: ctx.presenters.pageListText(row.ocrPages),
                })
              "
            >
              <span class="shrink-0 text-[11px] text-purple-600">
                {{
                  $t('pages.ai.knowledge.ocrBadge', {
                    count: ctx.presenters.pageListText(row.ocrPages).split('、')
                      .length,
                  })
                }}
              </span>
            </Tooltip>
            <Tooltip
              v-if="row.unreadablePages"
              :title="
                $t('pages.ai.knowledge.ocrUnreadableTip', {
                  pages: ctx.presenters.pageListText(row.unreadablePages),
                })
              "
            >
              <span class="shrink-0 text-[11px] text-orange-500">
                {{
                  $t('pages.ai.knowledge.ocrUnreadableBadge', {
                    count: ctx.presenters
                      .pageListText(row.unreadablePages)
                      .split('、').length,
                  })
                }}
              </span>
            </Tooltip>
            <!-- 低置信标签点击直达校对抽屉并定位首个低置信页 -->
            <button
              v-if="firstLowConfidencePage(row)"
              class="shrink-0 cursor-pointer text-[11px] text-amber-600 underline decoration-dashed underline-offset-2 hover:text-amber-700"
              @click="ctx.openProofread(row, firstLowConfidencePage(row))"
            >
              {{
                $t('pages.ai.knowledge.lowConfidenceBadge', {
                  count: ctx.presenters
                    .pageListText(row.lowConfidencePages)
                    .split('、').length,
                })
              }}
            </button>
            <template v-if="proofreadStatusOf(row)">
              <Tooltip
                v-if="row.proofreadSyncStatus === 'failed'"
                :title="
                  row.proofreadSyncError ||
                  $t('pages.ai.knowledge.proofread.statusFailed')
                "
              >
                <button
                  class="shrink-0 cursor-pointer text-[11px] text-red-500 underline decoration-dashed underline-offset-2 hover:text-red-600"
                  @click="ctx.openProofread(row)"
                >
                  {{ $t(proofreadStatusOf(row)!.key) }}
                </button>
              </Tooltip>
              <span
                v-else
                class="shrink-0 text-[11px]"
                :class="[proofreadStatusOf(row)?.className]"
              >
                {{ $t(proofreadStatusOf(row)!.key) }}
              </span>
            </template>
          </div>
        </div>
      </template>
      <template #stage="{ row }">
        <div class="flex min-w-0 flex-col items-center gap-0.5">
          <span class="inline-flex items-center gap-1">
            <Tag :color="ctx.presenters.stageOf(row).color">
              {{ ctx.presenters.stageLabel(row) }}
            </Tag>
            <!-- 重试次数只在非 0 时出现，避免单独占一列（表格宽度预算紧张） -->
            <Tooltip
              v-if="row.attempts > 0"
              :title="
                $t('pages.ai.knowledge.stageAttemptsTip', {
                  count: row.attempts,
                })
              "
            >
              <span class="text-muted-foreground text-[11px]">
                ×{{ row.attempts }}
              </span>
            </Tooltip>
          </span>
          <!-- 索引进度来自阶段边界写库 + 5 秒轮询，仅展示用途 -->
          <Tooltip
            v-if="ctx.presenters.showStageProgress(row)"
            :title="
              $t('pages.ai.knowledge.stageProgressTip', {
                percent: row.indexProgress,
              })
            "
          >
            <Progress
              :percent="row.indexProgress"
              :show-info="false"
              class="!m-0"
              size="small"
            />
          </Tooltip>
        </div>
      </template>
      <template #source="{ row }">
        <Tooltip
          v-if="documentSourceOf(row).documentId"
          :title="
            $t('pages.ai.knowledge.sourceDocumentTip', {
              id: documentSourceOf(row).documentId,
            })
          "
        >
          <Tag color="blue">
            {{ $t('pages.ai.knowledge.sourceDocumentCenter') }}
          </Tag>
        </Tooltip>
        <Tag v-else>{{ $t('pages.ai.knowledge.sourceDirect') }}</Tag>
      </template>
      <template #code="{ row }">
        <div class="truncate font-mono text-xs" :title="row.code">
          {{ row.code }}
        </div>
      </template>
      <template #fileSize="{ row }">{{ formatSize(row.fileSize) }}</template>
      <template #indexedAt="{ row }">
        <div v-if="row.indexedAt" class="flex flex-col leading-tight">
          <span>{{ ctx.presenters.dateTimeParts(row.indexedAt).date }}</span>
          <span class="text-muted-foreground text-[11px]">
            {{ ctx.presenters.dateTimeParts(row.indexedAt).time }}
          </span>
        </div>
        <span v-else class="text-muted-foreground">-</span>
      </template>
      <template #action="{ row }">
        <Space :size="2">
          <Button
            v-if="row.canProofread"
            v-access:code="['ai:knowledge:document:reprocess']"
            size="small"
            type="link"
            @click="ctx.openProofread(row)"
          >
            {{ $t('pages.ai.knowledge.proofread.entry') }}
          </Button>
          <Button
            v-if="ctx.canRead && row.status === 'Ready'"
            :icon="h(EyeOutlined)"
            size="small"
            type="link"
            @click="ctx.openChunks(row)"
          >
            {{ $t('pages.ai.knowledge.viewDocument') }}
          </Button>
          <Dropdown
            v-if="ctx.rowActions.rowActionItems(row).length > 0"
            :menu="{
              items: ctx.rowActions.rowActionItems(row),
              onClick: (info: { key: number | string }) =>
                ctx.rowActions.handleRowAction(String(info.key), row),
            }"
            :trigger="['click']"
          >
            <Button :icon="h(MoreOutlined)" size="small" type="link">
              {{ $t('pages.common.more') }}
            </Button>
          </Dropdown>
        </Space>
      </template>
      <template #empty>
        <div class="flex flex-col items-center gap-2 py-8">
          <template v-if="ctx.filtersActive">
            <span class="text-muted-foreground text-sm">
              {{ $t('pages.ai.knowledge.documentsFilterEmpty') }}
            </span>
            <Button
              :icon="h(ClearOutlined)"
              size="small"
              @click="ctx.clearFilter"
            >
              {{ $t('pages.ai.knowledge.clearFilter') }}
            </Button>
          </template>
          <template v-else>
            <span class="text-muted-foreground text-sm">
              {{ $t('pages.ai.knowledge.documentsEmptyAction') }}
            </span>
            <Tooltip v-if="ctx.canUpload" :title="ctx.uploadDisabledReason">
              <span>
                <Button
                  :disabled="ctx.uploadDisabled"
                  :icon="h(UploadOutlined)"
                  size="small"
                  type="primary"
                  @click="ctx.openUploadModal"
                >
                  {{
                    ctx.uploadActiveCount > 0
                      ? $t('pages.ai.knowledge.uploadQueueActive', {
                          count: ctx.uploadActiveCount,
                        })
                      : $t('pages.ai.knowledge.uploadDocument')
                  }}
                </Button>
              </span>
            </Tooltip>
            <Tooltip :title="ctx.importDisabledReason">
              <span>
                <Button
                  :disabled="!ctx.canImportFromCenter"
                  :icon="h(PlusOutlined)"
                  size="small"
                  @click="ctx.openPicker"
                >
                  {{ $t('pages.ai.knowledge.importFromDocumentCenterEmpty') }}
                </Button>
              </span>
            </Tooltip>
          </template>
        </div>
      </template>
    </VxeGrid>
  </div>
</template>
