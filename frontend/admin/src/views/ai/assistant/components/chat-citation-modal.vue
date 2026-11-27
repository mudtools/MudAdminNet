<script setup lang="ts">
import type { AiChatCitation } from '@/api/ai/chat/model';

import { computed, ref } from 'vue';

import { aiKnowledgeDownload } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { downloadFileFromBlob } from '@/utils/download';
import {
  Alert,
  Button,
  Descriptions,
  DescriptionsItem,
  message,
  Modal,
} from 'antdv-next';

const props = defineProps<{
  citation?: AiChatCitation | null;
  open: boolean;
}>();
const emit = defineEmits<{
  'update:open': [value: boolean];
}>();

const { hasAccessByCodes } = useAccess();
const canRead = computed(() => hasAccessByCodes(['ai:knowledge:read']));
const downloading = ref(false);

async function handleDownload() {
  if (!props.citation || !canRead.value) {
    return;
  }
  downloading.value = true;
  try {
    const blob = await aiKnowledgeDownload(
      props.citation.knowledgeId,
      props.citation.documentId,
    );
    downloadFileFromBlob({ fileName: props.citation.fileName, source: blob });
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
          {{ citation.fileName }}
        </DescriptionsItem>
        <DescriptionsItem label="片段">
          第 {{ citation.chunkNo }} 段 · 原始相关度
          {{
            Number.isFinite(citation.score) ? citation.score.toFixed(4) : '-'
          }}
        </DescriptionsItem>
      </Descriptions>
      <div
        class="bg-muted mt-3 max-h-[320px] overflow-auto rounded-md p-3 text-sm leading-6 whitespace-pre-wrap"
      >
        {{ citation.snippet }}
      </div>
      <Alert
        v-if="!canRead"
        class="mt-3"
        message="你当前没有知识原文读取权限，仅可查看已脱敏的引用片段。"
        type="info"
        show-icon
      />
      <div class="mt-4 flex justify-end">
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
