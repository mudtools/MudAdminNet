<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import {
  Alert,
  Button,
  Descriptions,
  DescriptionsItem,
  message,
  Modal,
} from 'antdv-next';

import { useAiViewContext } from '../provider';
import HighlightedSnippet from './highlighted-snippet.vue';

const props = defineProps<{
  citation?: AiChatCitation | null;
  open: boolean;
}>();
const emit = defineEmits<{
  'update:open': [value: boolean];
}>();

const context = useAiViewContext();
/** 平台未注入下载实现（如业务端只读引用）时不展示下载入口 */
const canRead = computed(
  () => Boolean(context.downloadCitation) && context.canDownloadCitation(),
);
/** 平台注入知识库路由能力时展示「查看知识库」入口 */
const canOpenSource = computed(() => Boolean(context.openCitationSource));

/** 原文定位信息（PRD-20 F5.1/F5.2）：页码 + 绝对字符区间，缺一则只展示已有部分 */
const locationText = computed(() => {
  if (!props.citation) {
    return '';
  }
  const parts: string[] = [];
  if (props.citation.page) {
    parts.push(`第 ${props.citation.page} 页`);
  }
  const { endPosition, startPosition } = props.citation;
  if (
    typeof startPosition === 'number' &&
    typeof endPosition === 'number' &&
    endPosition > startPosition
  ) {
    parts.push(`区间 ${startPosition}\u2013${endPosition}`);
  }
  if (props.citation.heading) {
    parts.push(props.citation.heading);
  }
  return parts.join(' · ');
});
const downloading = ref(false);

function handleOpenSource() {
  if (!props.citation || !context.openCitationSource) {
    return;
  }
  context.openCitationSource(props.citation);
  emit('update:open', false);
}

async function handleDownload() {
  if (!props.citation || !canRead.value || !context.downloadCitation) {
    return;
  }
  downloading.value = true;
  try {
    await context.downloadCitation(props.citation);
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '原文下载失败');
  } finally {
    downloading.value = false;
  }
}
</script>

<template>
  <Modal
    :open="open"
    title="引用详情"
    width="680px"
    @cancel="emit('update:open', false)"
  >
    <template v-if="citation">
      <Descriptions :column="1" size="small">
        <DescriptionsItem label="知识库">
          {{ citation.knowledgeName }}
        </DescriptionsItem>
        <DescriptionsItem label="文件">
          <span v-if="citation.documentCode" class="font-mono">{{
            citation.documentCode
          }}</span>
          <span v-if="citation.documentCode"> · </span>
          {{ citation.fileName }}
        </DescriptionsItem>
        <DescriptionsItem label="片段">
          第 {{ citation.chunkNo }} 段 · 原始相关度
          {{
            Number.isFinite(citation.score) ? citation.score.toFixed(4) : '-'
          }}
        </DescriptionsItem>
        <DescriptionsItem v-if="locationText" label="位置">
          {{ locationText }}
        </DescriptionsItem>
      </Descriptions>
      <div
        class="bg-muted mt-3 max-h-[320px] overflow-auto rounded-md p-3 text-sm leading-6 whitespace-pre-wrap"
      >
        <HighlightedSnippet
          :ranges="citation.highlightRanges"
          :text="citation.snippet"
        />
      </div>
      <Alert
        v-if="!canRead"
        class="mt-3"
        message="你当前没有知识原文读取权限，仅可查看已脱敏的引用片段。"
        type="info"
        show-icon
      />
      <div class="mt-4 flex justify-end gap-2">
        <Button v-if="canOpenSource" @click="handleOpenSource">
          查看知识库
        </Button>
        <Button
          v-if="canRead"
          :loading="downloading"
          type="primary"
          @click="handleDownload"
        >
          下载原文
        </Button>
      </div>
    </template>
  </Modal>
</template>
