<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { computed, ref } from 'vue';

import { documentPolicy, documentShareCreate } from '@/api/document';
import { useVbenModal } from '@/components';
import {
  createDocumentSelectorSource,
  documentSelectorColumns,
  documentStateLabels,
  documentStatusOptions,
  toDocumentSelectorItem,
} from '@/components/selectors';
import { buildShareUrl, errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { cacheItems, hydrateSelectorItems } from '@mud/selectors';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
} from 'antdv-next';

interface DocumentSharePayload {
  documents?: DocumentItem[];
}

interface CreatedShare {
  name: string;
  url: string;
}

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 分享只对具备 `share` 动作的文档开放：权限由后端逐行下发，数据源只负责置灰 */
const sourceOptions = { requiresAction: 'share' } as const;
const documentSource = createDocumentSelectorSource(sourceOptions);
const documentColumns = computed(() => documentSelectorColumns(t));

const step = ref<'form' | 'result'>('form');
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
/** 已选文档主键；名称由选择器的会话缓存回显，跨页选择不丢 */
const documentKeys = ref<string[]>([]);

const title = computed(() =>
  documentKeys.value.length > 1
    ? t('pages.document.list.batchShareTitle', {
        count: documentKeys.value.length,
      })
    : t('pages.document.list.shareTitle'),
);

const okText = computed(() =>
  step.value === 'result'
    ? t('pages.document.share.close')
    : t('pages.document.share.createShare'),
);

const confirmDisabled = computed(
  () => step.value === 'form' && documentKeys.value.length === 0,
);

const [BasicModal, modalApi] = useVbenModal({
  width: 670,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentSharePayload>();
    const preset = data.documents ?? [];
    // 预置文档来自列表页，字段直接复用这些行，避免打开弹窗时再按 ID 回查一次
    cacheItems(
      documentSource.id,
      preset.map((row) => toDocumentSelectorItem(row, sourceOptions)),
    );
    documentKeys.value = preset.map((row) => String(row.id));
    step.value = 'form';
    formData.value = { expireDays: 7, maxVisit: null, password: '' };
    createdShares.value = [];
    failures.value = [];
    void loadPolicy();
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

function setDocumentKeys(value: string | string[] | undefined) {
  documentKeys.value = Array.isArray(value) ? value : value ? [value] : [];
}

/** 已选 key 还原成文档行：缓存优先，只有缓存缺失时才回查 */
async function resolveDocuments(): Promise<DocumentItem[]> {
  const { items } = await hydrateSelectorItems(
    documentSource,
    documentKeys.value,
  );
  const byKey = new Map(
    items.map((item) => [item.key, item.raw as DocumentItem | undefined]),
  );
  return documentKeys.value
    .map((key) => byKey.get(key))
    .filter((row): row is DocumentItem => Boolean(row));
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
  if (step.value === 'result') {
    await modalApi.close();
    return;
  }
  if (documentKeys.value.length === 0) {
    message.warning(t('pages.document.share.selectAtLeastOne'));
    return;
  }
  if (documentKeys.value.length > batchLimit.value) {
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
    const documents = await resolveDocuments();
    if (documents.length === 0) {
      message.warning(t('pages.document.share.selectAtLeastOne'));
      return;
    }
    const expireTime = new Date(
      Date.now() + formData.value.expireDays * 24 * 60 * 60 * 1000,
    ).toISOString();
    const results = await Promise.allSettled(
      documents.map(async (document) => ({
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
          `${documents[index]?.name ?? t('pages.document.list.documentFallback')}：${errorMessage(item.reason, t('pages.document.list.createFailed'))}`,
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
    <div v-if="step === 'result'" class="flex flex-col gap-3">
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
        {{ $t('pages.document.share.selectDocumentsHint') }}
      </div>
      <FormItem :label="$t('pages.document.share.document')" name="documentIds">
        <SelectorField
          :key="`share-${batchLimit}`"
          :columns="documentColumns"
          default-status="Published"
          :max-select="batchLimit"
          mode="multiple"
          :model-value="documentKeys"
          :placeholder="$t('pages.document.share.documentsPlaceholder')"
          :source="documentSource"
          :status-labels="documentStateLabels(t)"
          :status-options="documentStatusOptions(t)"
          :title="$t('pages.document.share.selectDocumentsTitle')"
          @update:model-value="setDocumentKeys"
        />
      </FormItem>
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
