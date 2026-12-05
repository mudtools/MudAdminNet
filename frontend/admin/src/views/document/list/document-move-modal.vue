<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';

import { ref } from 'vue';

import { documentBatchMove } from '@/api/document';
import { useVbenModal } from '@/components';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, message } from 'antdv-next';

interface DocumentMovePayload {
  categories?: DocumentCategory[];
  ids?: string[];
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const ids = ref<string[]>([]);
const categories = ref<DocumentCategory[]>([]);
const categoryId = ref('');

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
    message.error(t('pages.document.list.selectTargetRequired'));
    return;
  }
  modalApi.lock(true);
  try {
    await documentBatchMove({ categoryId: categoryId.value, ids: ids.value });
    message.success(
      t('pages.document.list.movedCount', { count: ids.value.length }),
    );
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.list.moveFailed')));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="$t('pages.document.list.moveTitle')">
    <Form :label-col="FORM_LABEL_COL" :model="{ categoryId }">
      <FormItem
        :label="$t('pages.document.list.targetCategory')"
        name="categoryId"
      >
        <DocumentCategorySelect
          v-model:value="categoryId"
          :categories="categories"
          :placeholder="$t('pages.document.list.selectTargetPlaceholder')"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
