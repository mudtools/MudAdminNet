<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';
import type { TableProps } from 'antdv-next';

import { computed, reactive, ref } from 'vue';

import {
  documentList,
  documentPolicy,
  documentShareCreate,
} from '@/api/document';
import { useVbenModal } from '@/components';
import { buildShareUrl, errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Table,
} from 'antdv-next';

interface DocumentSharePayload {
  documents?: DocumentItem[];
}

interface CreatedShare {
  name: string;
  url: string;
}

type ShareStep = 'form' | 'result' | 'select';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const documents = ref<DocumentItem[]>([]);
const step = ref<ShareStep>('form');
const presetMode = ref(true);
const maxExpireDays = ref(365);
const defaultExpireDays = ref(7);
const batchLimit = ref(50);
const createdShares = ref<CreatedShare[]>([]);
const failures = ref<string[]>([]);
const formData = ref<{
  expireDays: number;
  maxVisit: null | number;
  password: string;
}>({
  expireDays: 7,
  maxVisit: null,
  password: '',
});

// 自选模式的文档选择状态：选择用 Map 维护，翻页与搜索不会丢失已选文档。
const selection = ref<Map<string, DocumentItem>>(new Map());
const candidates = ref<DocumentItem[]>([]);
const candidateLoading = ref(false);
const candidateKeyword = ref('');
const candidatePage = reactive({ pageNum: 1, pageSize: 10, total: 0 });

const title = computed(() =>
  step.value === 'select'
    ? t('pages.document.share.selectDocumentsTitle')
    : documents.value.length > 1
      ? t('pages.document.list.batchShareTitle', {
          count: documents.value.length,
        })
      : t('pages.document.list.shareTitle'),
);

const okText = computed(() => {
  if (step.value === 'select') {
    return t('pages.document.share.nextStep');
  }
  return step.value === 'result'
    ? t('pages.document.share.close')
    : t('pages.document.share.createShare');
});

const confirmDisabled = computed(
  () => step.value === 'select' && selection.value.size === 0,
);

const selectedKeys = computed(() => [...selection.value.keys()]);

const candidateColumns = computed<TableProps['columns']>(() => [
  {
    dataIndex: 'name',
    ellipsis: true,
    title: t('pages.document.list.name'),
  },
  {
    dataIndex: 'categoryName',
    ellipsis: true,
    title: t('pages.document.share.category'),
    width: 140,
  },
  {
    dataIndex: 'updateTime',
    title: t('pages.document.list.updateTime'),
    width: 170,
  },
]);

const candidateRowSelection = computed<TableProps['rowSelection']>(() => ({
  type: 'checkbox',
  preserveSelectedRowKeys: true,
  selectedRowKeys: selectedKeys.value,
  onChange: handleSelectionChange,
}));

const candidatePagination = computed<TableProps['pagination']>(() => ({
  current: candidatePage.pageNum,
  pageSize: candidatePage.pageSize,
  showSizeChanger: true,
  showQuickJumper: true,
  showTotal: (total: number) =>
    t('pages.document.share.paginationTotal', { total }),
  total: candidatePage.total,
  onChange: handleCandidatePageChange,
}));

const [BasicModal, modalApi] = useVbenModal({
  width: 670,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentSharePayload>();
    documents.value = data.documents ?? [];
    presetMode.value = documents.value.length > 0;
    step.value = presetMode.value ? 'form' : 'select';
    selection.value = new Map();
    candidates.value = [];
    candidateKeyword.value = '';
    candidatePage.pageNum = 1;
    candidatePage.total = 0;
    formData.value = { expireDays: 7, maxVisit: null, password: '' };
    createdShares.value = [];
    failures.value = [];
    void loadPolicy();
    if (!presetMode.value) {
      void loadCandidates();
    }
    return null;
  },
  onConfirm: handleConfirm,
});

async function loadPolicy() {
  try {
    const policy = await documentPolicy();
    maxExpireDays.value = policy.shareMaxExpireDays || 365;
    defaultExpireDays.value = policy.shareDefaultExpireDays || 7;
    batchLimit.value = policy.batchOperationMaxCount || 50;
    formData.value.expireDays = Math.min(
      defaultExpireDays.value,
      maxExpireDays.value,
    );
  } catch {
    // 策略获取失败时沿用默认值，提交仍由后端校验。
  }
}

async function loadCandidates() {
  candidateLoading.value = true;
  try {
    const result = await documentList({
      keyword: candidateKeyword.value.trim() || undefined,
      pageNum: candidatePage.pageNum,
      pageSize: candidatePage.pageSize,
      status: 'Published',
    });
    // 后端逐行返回动作集合；这里只做"是否可分享"的前端过滤，不重复推断文档状态。
    candidates.value = result.rows.filter((item) =>
      item.allowedActions?.includes('share'),
    );
    candidatePage.total = result.total;
  } catch (caught) {
    candidates.value = [];
    candidatePage.total = 0;
    message.error(
      errorMessage(caught, t('pages.document.share.selectDocumentsFailed')),
    );
  } finally {
    candidateLoading.value = false;
  }
}

function handleCandidateSearch() {
  candidatePage.pageNum = 1;
  void loadCandidates();
}

function handleCandidatePageChange(pageNum: number, pageSize: number) {
  candidatePage.pageNum = pageNum;
  candidatePage.pageSize = pageSize;
  void loadCandidates();
}

/** 只维护当前页的勾选增量，其他页面的已选记录保留在 Map 中。 */
function handleSelectionChange(keys: (number | string)[], rows: unknown[]) {
  const next = new Map(selection.value);
  const rowMap = new Map(candidates.value.map((row) => [row.id, row]));
  for (const id of rowMap.keys()) {
    if (keys.some((key) => String(key) === id)) {
      const row = rowMap.get(id);
      if (row) {
        next.set(id, row);
      }
    } else {
      next.delete(id);
    }
  }
  // onChange 的 rows 是本次变更涉及的记录，补入以防翻页后取不到展示字段。
  for (const row of rows) {
    const item = row as DocumentItem;
    if (keys.some((key) => String(key) === item.id)) {
      next.set(item.id, item);
    }
  }
  selection.value = next;
}

async function copyLink(url: string) {
  try {
    await navigator.clipboard.writeText(url);
    message.success(t('pages.document.list.linkCopied'));
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.copyLinkFailed')),
    );
  }
}

async function handleConfirm() {
  if (step.value === 'select') {
    if (selection.value.size === 0) {
      message.warning(t('pages.document.share.selectAtLeastOne'));
      return;
    }
    documents.value = [...selection.value.values()];
    step.value = 'form';
    return;
  }
  if (step.value === 'result') {
    await modalApi.close();
    return;
  }
  if (documents.value.length === 0) {
    return;
  }
  if (documents.value.length > batchLimit.value) {
    message.error(
      t('pages.document.share.batchLimitExceeded', {
        count: batchLimit.value,
      }),
    );
    return;
  }
  if (formData.value.expireDays > maxExpireDays.value) {
    message.error(
      t('pages.document.list.expireDaysExceeded', {
        days: maxExpireDays.value,
      }),
    );
    return;
  }
  modalApi.lock(true);
  try {
    const expireTime = new Date(
      Date.now() + formData.value.expireDays * 24 * 60 * 60 * 1000,
    ).toISOString();
    const results = await Promise.allSettled(
      documents.value.map(async (document) => ({
        document,
        result: await documentShareCreate({
          documentId: document.id,
          expireTime,
          maxVisit:
            formData.value.maxVisit === null
              ? null
              : String(formData.value.maxVisit),
          password: formData.value.password.trim() || null,
        }),
      })),
    );
    createdShares.value = [];
    failures.value = [];
    results.forEach((item, index) => {
      if (item.status === 'fulfilled') {
        createdShares.value.push({
          name: item.value.document.name,
          url: buildShareUrl(item.value.result.shareCode),
        });
      } else {
        failures.value.push(
          `${documents.value[index]?.name ?? t('pages.document.list.documentFallback')}：${errorMessage(item.reason, t('pages.document.list.createFailed'))}`,
        );
      }
    });
    if (createdShares.value.length === 0) {
      message.error(t('pages.document.list.shareCreateFailed'));
      return;
    }
    step.value = 'result';
    if (failures.value.length === 0) {
      message.success(
        t('pages.document.list.shareCreated', {
          count: createdShares.value.length,
        }),
      );
    } else {
      message.warning(
        t('pages.document.list.partialSuccess', {
          failed: failures.value.length,
          success: createdShares.value.length,
        }),
      );
    }
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.list.shareCreateError')),
    );
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal
    :confirm-disabled="confirmDisabled"
    :confirm-text="okText"
    :title="title"
  >
    <div v-if="step === 'select'" class="flex flex-col gap-3">
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.document.share.selectDocumentsHint') }}
      </div>
      <div class="flex items-center gap-2">
        <Input
          v-model:value="candidateKeyword"
          allow-clear
          :placeholder="$t('pages.document.share.searchDocuments')"
          @press-enter="handleCandidateSearch"
        />
        <Button @click="handleCandidateSearch">
          {{ $t('pages.common.query') }}
        </Button>
      </div>
      <Table
        :columns="candidateColumns"
        :data-source="candidates"
        :loading="candidateLoading"
        :pagination="candidatePagination"
        :row-selection="candidateRowSelection"
        :height="400"
        row-key="id"
        size="small"
      >
        <template #emptyText>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.document.share.noShareableDocuments') }}
          </span>
        </template>
        <template #bodyCell="{ column, record }">
          <template v-if="column.dataIndex === 'categoryName'">
            {{ record.categoryName || '-' }}
          </template>
          <template v-else-if="column.dataIndex === 'updateTime'">
            {{ formatDateTime(record.updateTime ?? undefined) || '-' }}
          </template>
        </template>
      </Table>
      <div class="text-muted-foreground text-xs">
        {{
          $t('pages.document.share.selectedCount', {
            count: selection.size,
          })
        }}
      </div>
    </div>
    <div v-else-if="step === 'result'" class="flex flex-col gap-3">
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.document.list.shareCreatedHint') }}
      </div>
      <div
        v-for="item in createdShares"
        :key="item.url"
        class="flex items-center gap-2"
      >
        <span class="min-w-0 flex-1 truncate text-sm" :title="item.url">
          {{ item.name }}：{{ item.url }}
        </span>
        <Button size="small" type="link" @click="copyLink(item.url)">
          {{ $t('pages.document.list.copy') }}
        </Button>
      </div>
      <div v-if="failures.length" class="text-xs text-red-500">
        <div v-for="item in failures" :key="item">{{ item }}</div>
      </div>
    </div>
    <Form v-else :label-col="FORM_LABEL_COL" :model="formData">
      <div class="text-muted-foreground mb-3 text-xs">
        {{ $t('pages.document.list.shareCodeHint') }}
      </div>
      <FormItem :label="$t('pages.document.list.expireDays')" name="expireDays">
        <InputNumber
          v-model:value="formData.expireDays"
          class="w-full"
          :max="maxExpireDays"
          :min="1"
        />
      </FormItem>
      <FormItem :label="$t('pages.document.list.maxVisit')" name="maxVisit">
        <InputNumber
          v-model:value="formData.maxVisit"
          class="w-full"
          :min="1"
          :placeholder="$t('pages.document.list.noLimit')"
        />
      </FormItem>
      <FormItem :label="$t('pages.document.list.accessCode')" name="password">
        <Input
          v-model:value="formData.password"
          allow-clear
          :maxlength="50"
          :placeholder="$t('pages.document.list.accessCodePlaceholder')"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
