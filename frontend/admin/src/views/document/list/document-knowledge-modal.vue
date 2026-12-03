<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { ref } from 'vue';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { documentKnowledgeImport } from '@/api/document';
import { useVbenModal } from '@/components';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, message, Select } from 'antdv-next';

interface DocumentKnowledgePayload {
  documents?: DocumentItem[];
}

const emit = defineEmits<{ reload: [] }>();

const documents = ref<DocumentItem[]>([]);
const knowledgeIds = ref<string[]>([]);
const knowledgeLoading = ref(false);
const knowledgeOptions = ref<
  Array<{ disabled: boolean; label: string; value: string }>
>([]);

const [BasicModal, modalApi] = useVbenModal({
  width: 520,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentKnowledgePayload>();
    documents.value = data.documents ?? [];
    knowledgeIds.value = [];
    void loadKnowledgeOptions();
    return null;
  },
  onConfirm: handleConfirm,
});

async function loadKnowledgeOptions() {
  knowledgeLoading.value = true;
  modalApi.modalLoading(true);
  try {
    const result = await aiKnowledgeList({ pageNum: 1, pageSize: 200 });
    knowledgeOptions.value = (result?.rows ?? []).map((item) => ({
      disabled: item.status !== '0',
      label: item.status === '0' ? item.name : `${item.name}（已禁用）`,
      value: String(item.id),
    }));
  } catch (caught) {
    knowledgeOptions.value = [];
    message.error(errorMessage(caught, '知识库选项加载失败'));
  } finally {
    knowledgeLoading.value = false;
    modalApi.modalLoading(false);
  }
}

async function handleConfirm() {
  if (knowledgeIds.value.length === 0) {
    message.error('请选择要导入的知识库');
    return;
  }
  modalApi.lock(true);
  try {
    const results = await Promise.allSettled(
      documents.value.map((document) =>
        documentKnowledgeImport(document.id, {
          knowledgeIds: knowledgeIds.value,
        }),
      ),
    );
    const successCount = results.filter(
      (item) => item.status === 'fulfilled',
    ).length;
    const failedCount = results.length - successCount;
    if (failedCount === 0) {
      message.success(`已提交 ${successCount} 个文档的知识库导入`);
    } else {
      message.error(`成功 ${successCount} 个，失败 ${failedCount} 个`);
    }
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '知识库导入失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal title="导入知识库">
    <Form :label-col="FORM_LABEL_COL" :model="{ knowledgeIds }">
      <div class="text-muted-foreground mb-3 text-xs">
        仅登记 OSS
        引用，不复制文件字节；导入后由知识库侧异步索引，可在列表“知识库”列查看状态。
      </div>
      <FormItem label="目标知识库" name="knowledgeIds">
        <Select
          v-model:value="knowledgeIds"
          class="w-full"
          mode="multiple"
          :loading="knowledgeLoading"
          :options="knowledgeOptions"
          option-filter-prop="label"
          placeholder="请选择知识库"
          show-search
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
