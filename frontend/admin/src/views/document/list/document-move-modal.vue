<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';

import { computed, ref } from 'vue';

import { documentBatchMove } from '@/api/document';
import { useVbenModal } from '@/components';
import { categorySelectOptions, errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, message, TreeSelect } from 'antdv-next';

interface DocumentMovePayload {
  categories?: DocumentCategory[];
  ids?: string[];
}

const emit = defineEmits<{ reload: [] }>();

const ids = ref<string[]>([]);
const categories = ref<DocumentCategory[]>([]);
const categoryId = ref('');

const categoryOptions = computed(() => categorySelectOptions(categories.value));

const [BasicModal, modalApi] = useVbenModal({
  width: 480,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentMovePayload>();
    ids.value = data.ids ?? [];
    categories.value = data.categories ?? [];
    categoryId.value = '';
    return null;
  },
  onConfirm: handleConfirm,
});

async function handleConfirm() {
  if (!categoryId.value) {
    message.error('请选择目标分类');
    return;
  }
  modalApi.lock(true);
  try {
    await documentBatchMove({ categoryId: categoryId.value, ids: ids.value });
    message.success(`已转移 ${ids.value.length} 个文档`);
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '批量转移失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal title="批量转移分类">
    <Form :label-col="FORM_LABEL_COL" :model="{ categoryId }">
      <FormItem label="目标分类" name="categoryId">
        <TreeSelect
          v-model:value="categoryId"
          class="w-full"
          placeholder="请选择目标分类"
          :tree-data="categoryOptions"
          tree-default-expand-all
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
