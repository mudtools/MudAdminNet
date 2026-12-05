<script setup lang="ts">
import type {
  ComputedDocumentShareStatus,
  DocumentShare,
} from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue';

import {
  documentShareCancel,
  documentShareList,
  documentShareRemove,
  documentShareRenew,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  buildShareUrl,
  errorMessage,
  getShareState,
  maskShareCode,
  shareStatusMeta,
} from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Checkbox,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import ShareSearch from './share-search.vue';

defineOptions({ name: 'DocumentShare' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canCancel = hasAccessByCodes(['document:share:cancel']);
const canRemove = hasAccessByCodes(['document:share:remove']);
const canRenew = hasAccessByCodes(['document:share:renew']);

const renewOpen = ref(false);
const renewRecord = ref<DocumentShare>();
const renewDays = ref(7);
const renewRegenerate = ref(false);
const renewing = ref(false);

const searchFormRef = ref<InstanceType<typeof ShareSearch>>();
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tableLoading = ref(false);
const now = ref(Date.now());
let timer: number | undefined;

const gridOptions = withDefaultVxeGridOptions<DocumentShare>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        now.value = Date.now();
        tableLoading.value = true;
        try {
          return await documentShareList({
            categoryId:
              values.categoryId && values.categoryId !== 'ALL'
                ? values.categoryId
                : undefined,
            documentName: String(values.documentName ?? '').trim() || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            shareCode: String(values.shareCode ?? '').trim() || undefined,
            status: (values.status || undefined) as
              ComputedDocumentShareStatus | undefined,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'document-share-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentShare>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

function shareState(record: DocumentShare) {
  return getShareState(record, now.value);
}

const shareStatusKeys: Record<string, string> = {
  Active: 'pages.document.share.statusActive',
  Cancelled: 'pages.document.share.statusCancelled',
  Expired: 'pages.document.share.statusExpired',
  LimitReached: 'pages.document.share.statusLimitReached',
};

function shareStatusLabel(state: ComputedDocumentShareStatus) {
  const key = shareStatusKeys[state];
  return key ? t(key) : shareStatusMeta[state].label;
}

async function loadCategories() {
  try {
    await loadCategoryTree();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.share.categoryLoadFailed')),
    );
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

async function handleCopyLink(record: DocumentShare) {
  try {
    await navigator.clipboard.writeText(buildShareUrl(record.shareCode));
    message.success(t('pages.document.share.copyLinkSuccess'));
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.share.copyLinkFailed')),
    );
  }
}

async function handleCancel(record: DocumentShare) {
  try {
    await documentShareCancel(record.id, record.version);
    message.success(t('pages.document.share.cancelSuccess'));
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.share.cancelFailed')));
  }
}

async function handleRemove(record: DocumentShare) {
  try {
    await documentShareRemove(record.id);
    message.success(t('pages.document.share.removeSuccess'));
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.share.removeFailed')));
  }
}

function openRenew(record: DocumentShare) {
  renewRecord.value = record;
  renewDays.value = 7;
  renewRegenerate.value = false;
  renewOpen.value = true;
}

async function submitRenew() {
  const record = renewRecord.value;
  if (!record) {
    return;
  }
  renewing.value = true;
  try {
    const result = await documentShareRenew(record.id, {
      expireDays: renewDays.value,
      regenerateCode: renewRegenerate.value,
      version: record.version,
    });
    const link = buildShareUrl(result.shareCode);
    renewOpen.value = false;
    await query();
    Modal.success({
      content: renewRegenerate.value
        ? t('pages.document.share.renewRegenerated', { link })
        : t('pages.document.share.renewSucceeded', { days: renewDays.value }),
      title: renewRegenerate.value
        ? t('pages.document.share.renewTitleRegenerated')
        : t('pages.document.share.renewTitleSuccess'),
    });
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.share.renewFailed')));
  } finally {
    renewing.value = false;
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
  timer = window.setInterval(() => {
    now.value = Date.now();
  }, 60_000);
});

onBeforeUnmount(() => {
  if (timer) {
    window.clearInterval(timer);
  }
});
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <ShareSearch
          ref="searchFormRef"
          :categories="categories"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.share.listTitle') }}
              </div>
            </template>
            <template #documentName="{ row }">
              <div class="font-medium">{{ row.documentName }}</div>
              <div class="text-muted-foreground text-xs">
                {{
                  $t('pages.document.share.createdLabel', {
                    time: formatTime(row.createTime),
                  })
                }}
              </div>
            </template>
            <template #createByName="{ row }">
              {{ row.createByName || '-' }}
            </template>
            <template #shareCode="{ row }">
              <span class="font-mono">{{ maskShareCode(row.shareCode) }}</span>
            </template>
            <template #link="{ row }">
              <Button size="small" type="link" @click="handleCopyLink(row)">
                {{ $t('pages.document.share.copyLink') }}
              </Button>
            </template>
            <template #password="{ row }">
              <Tag :color="row.hasPassword ? 'orange' : 'default'">
                {{
                  row.hasPassword
                    ? $t('pages.document.share.passwordSet')
                    : $t('pages.document.share.passwordNone')
                }}
              </Tag>
            </template>
            <template #visitCount="{ row }">
              {{ row.visitCount
              }}<span v-if="row.maxVisit"> / {{ row.maxVisit }}</span>
            </template>
            <template #expireTime="{ row }">
              {{ formatTime(row.expireTime) }}
            </template>
            <template #status="{ row }">
              <Tag :color="shareStatusMeta[shareState(row)].color">
                {{ shareStatusLabel(shareState(row)) }}
              </Tag>
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canRenew && shareState(row) !== 'Cancelled'"
                  size="small"
                  type="link"
                  @click="openRenew(row)"
                >
                  {{ $t('pages.document.share.renew') }}
                </Button>
                <Popconfirm
                  v-if="canCancel && shareState(row) === 'Active'"
                  :title="$t('pages.document.share.cancelConfirm')"
                  @confirm="handleCancel(row)"
                >
                  <Button size="small" type="link">
                    {{ $t('pages.common.cancel') }}
                  </Button>
                </Popconfirm>
                <Popconfirm
                  v-if="canRemove"
                  :title="$t('pages.document.share.removeConfirm')"
                  @confirm="handleRemove(row)"
                >
                  <Button danger size="small" type="link">
                    {{ $t('pages.common.delete') }}
                  </Button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <Modal
      v-model:open="renewOpen"
      :confirm-loading="renewing"
      :ok-text="$t('pages.document.share.save')"
      :title="$t('pages.document.share.renewModalTitle')"
      @ok="submitRenew"
    >
      <div class="space-y-4">
        <div>
          <div class="mb-1 text-sm">
            {{ $t('pages.document.share.renewDays') }}
          </div>
          <InputNumber
            v-model:value="renewDays"
            :max="365"
            :min="1"
            class="w-full"
          />
        </div>
        <Checkbox v-model:checked="renewRegenerate">
          {{ $t('pages.document.share.renewRegenerateLabel') }}
        </Checkbox>
      </div>
    </Modal>
  </Page>
</template>
