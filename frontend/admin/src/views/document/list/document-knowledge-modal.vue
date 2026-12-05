<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { ref } from 'vue';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { documentKnowledgeImport } from '@/api/document';
import { useVbenModal } from '@/components';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, message, Select } from 'antdv-next';

interface DocumentKnowledgePayload {
  documents?: DocumentItem[];
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const documents = ref<DocumentItem[]>([]);
const knowledgeIds = ref<string[]>([]);
const knowledgeLoading = ref(false);
const knowledgeOptions = ref<
  Array<{ disabled: boolean; label: string; value: string }>
>([]);
/** 已展示过的选项缓存：远端搜索替换列表时保留已选项的名称。 */
const knowledgeCache = new Map<
  string,
  { disabled: boolean; label: string; value: string }
>();

function mergeKnowledgeOptions(
  rows: Array<{ id: number | string; name: string; status: string }>,
) {
  for (const item of rows) {
    knowledgeCache.set(String(item.id), {
      disabled: item.status !== '0',
      label:
        item.status === '0'
          ? item.name
          : t('pages.document.list.disabledKnowledge', { name: item.name }),
      value: String(item.id),
    });
  }
  knowledgeOptions.value = [...knowledgeCache.values()];
}

async function searchKnowledge(keyword: string) {
  const trimmed = keyword.trim();
  if (!trimmed) {
    return;
  }
  knowledgeLoading.value = true;
  try {
    const result = await aiKnowledgeList({
      keyword: trimmed,
      pageNum: 1,
      pageSize: 50,
    });
    mergeKnowledgeOptions(result?.rows ?? []);
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.knowledgeSearchFailed')),
    );
  } finally {
    knowledgeLoading.value = false;
  }
}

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
    const result = await aiKnowledgeList({ pageNum: 1, pageSize: 50 });
    mergeKnowledgeOptions(result?.rows ?? []);
  } catch (caught) {
    knowledgeOptions.value = [];
    message.error(
      errorMessage(caught, t('pages.document.list.knowledgeOptionsFailed')),
    );
  } finally {
    knowledgeLoading.value = false;
    modalApi.modalLoading(false);
  }
}

async function handleConfirm() {
  if (knowledgeIds.value.length === 0) {
    message.error(t('pages.document.list.selectKnowledgeRequired'));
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
      message.success(
        t('pages.document.list.knowledgeImportSubmitted', {
          count: successCount,
        }),
      );
    } else {
      message.error(
        t('pages.document.list.partialSuccess', {
          failed: failedCount,
          success: successCount,
        }),
      );
    }
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.knowledgeImportFailed')),
    );
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="$t('pages.document.list.knowledgeImport')">
    <Form :label-col="FORM_LABEL_COL" :model="{ knowledgeIds }">
      <div class="text-muted-foreground mb-3 text-xs">
        {{ $t('pages.document.list.knowledgeHint') }}
      </div>
      <FormItem
        :label="$t('pages.document.list.targetKnowledge')"
        name="knowledgeIds"
      >
        <Select
          v-model:value="knowledgeIds"
          class="w-full"
          :filter-option="false"
          :loading="knowledgeLoading"
          mode="multiple"
          :options="knowledgeOptions"
          :placeholder="$t('pages.document.list.selectKnowledgePlaceholder')"
          show-search
          @search="searchKnowledge"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
