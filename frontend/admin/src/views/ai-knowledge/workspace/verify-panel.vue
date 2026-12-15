<script setup lang="ts">
import type { AiKnowledgePreviewItem } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { computed, ref } from 'vue';

import { useAdminAiPlatform } from '@/views/ai/assistant/platform';
import { AiDialog } from '@mud/ai/views';
import { useI18n } from '@mud/ui/locales';
import { Alert, Empty, Segmented } from 'antdv-next';

import RecallWorkbench from '../components/recall-workbench.vue';

defineOptions({ name: 'AiKnowledgeVerifyPanel' });

const props = defineProps<{
  canChat: boolean;
  /** 召回测试：需要 ai:knowledge:query + ReadBit */
  canPreview: boolean;
  /** 分段正文需要 ai:knowledge:read + ReadBit */
  canRead: boolean;
  knowledgeId: string;
  knowledgeName: string;
  /** 库级元数据 schema JSON；召回测试条件构造器的字段来源（未声明时为空） */
  metadataSchemaJson?: null | string;
  /** 库级查询增强开关；开启后召回测试可选用多查询扩展 */
  queryExpansionEnabled?: boolean;
  readyCount: number;
  /** 工作台摘要返回的库级重排模型；作为召回测试下拉的默认值 */
  rerankModelKey?: null | string;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const verifyTab = ref(props.canPreview ? 'preview' : 'chat');

/** 两种自验模式是并列关系，用分段控件切换，避免与页签栏再铺一层标签 */
const modeOptions = computed(() => [
  ...(props.canPreview
    ? [{ label: t('pages.ai.knowledge.recallTest'), value: 'preview' }]
    : []),
  ...(props.canChat
    ? [{ label: t('pages.ai.knowledge.chatVerify'), value: 'chat' }]
    : []),
]);

const modeHint = computed(() =>
  verifyTab.value === 'preview'
    ? t('pages.ai.knowledge.previewModeHint')
    : t('pages.ai.knowledge.chatModeHint'),
);

const chatGate = computed(() => {
  if (!props.canChat) {
    return t('pages.ai.knowledge.chatNoPermission');
  }
  if (!props.canRead) {
    return t('pages.ai.knowledge.chatNoReadPermission');
  }
  if (props.readyCount === 0) {
    return t('pages.ai.knowledge.chatNoReadyDocuments');
  }
  return '';
});

// —— 召回测试：唯一实现位于 recall-workbench，工作台与召回测试页共用 ——
const workbenchRef = ref<InstanceType<typeof RecallWorkbench> | null>(null);
const recallTargets = computed(() => [
  {
    id: props.knowledgeId,
    metadataSchemaJson: props.metadataSchemaJson ?? null,
    name: props.knowledgeName,
    queryExpansionEnabled: props.queryExpansionEnabled === true,
    readyCount: props.readyCount,
    rerankModelKey: props.rerankModelKey ?? null,
  },
]);

const aiPlatform = useAdminAiPlatform();
const panelPlatform = computed(() => ({
  ...aiPlatform,
  openCitationSource: (citation: { chunkId: ID; documentId: ID }) => {
    if (!props.canRead) {
      return;
    }
    const items: AiKnowledgePreviewItem[] =
      workbenchRef.value?.getItems?.() ?? [];
    workbenchRef.value?.openChunks?.({
      chunkId: citation.chunkId,
      documentId: citation.documentId,
      fileName:
        items.find(
          (item) => String(item.documentId) === String(citation.documentId),
        )?.fileName ?? '',
      knowledgeId: props.knowledgeId,
    });
  },
}));
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <template v-if="canPreview || canChat">
      <!-- 模式切换 + 一句话说明用途，替代原来嵌套的第二层标签栏 -->
      <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <Segmented
          v-if="modeOptions.length > 1"
          v-model:value="verifyTab"
          :options="modeOptions"
          size="small"
        />
        <span v-else class="text-sm font-medium">{{
          modeOptions[0]?.label
        }}</span>
        <span class="text-muted-foreground text-xs">{{ modeHint }}</span>
      </div>

      <!--
        召回测试：查询区在上、结果区占满剩余高度。
        两种模式都用 v-show 保持挂载：切换时不丢召回结果，也不会重建问答会话。
      -->
      <div
        v-show="verifyTab === 'preview'"
        class="flex min-h-0 flex-1 flex-col gap-3"
      >
        <RecallWorkbench
          ref="workbenchRef"
          :can-read="canRead"
          :show-export="true"
          :targets="recallTargets"
        />
      </div>

      <!-- 问答自验：整块交给 AI 对话组件，撑满剩余高度 -->
      <div
        v-show="verifyTab === 'chat'"
        class="flex min-h-0 flex-1 flex-col gap-3"
      >
        <Alert v-if="chatGate" :message="chatGate" show-icon type="warning" />
        <div v-else class="min-h-0 flex-1">
          <AiDialog
            embedded
            :knowledge-base-id="knowledgeId"
            :platform="panelPlatform"
            :scope-name="knowledgeName"
            :show-session-sidebar="false"
          />
        </div>
      </div>
    </template>

    <div v-else class="flex flex-1 items-center justify-center">
      <Empty :description="$t('pages.ai.knowledge.verifyNoPermission')" />
    </div>
  </div>
</template>
