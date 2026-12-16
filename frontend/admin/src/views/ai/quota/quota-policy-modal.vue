<script setup lang="ts">
import type { AiQuotaPolicyBo, AiQuotaPolicyVo } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import {
  aiQuotaPolicyAdd,
  aiQuotaPolicyPage,
  aiQuotaPolicyRemove,
  aiQuotaPolicyUpdate,
} from '@/api/ai/quota';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Input, InputNumber, Table } from 'antdv-next';

/**
 * 额度策略管理：策略是纯数值模板，多个「主体 × 模型」绑定可共享；
 * 改值对全部引用绑定立即生效，因此编辑时展示被引用数量并二次确认删除语义。
 */
const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const rows = ref<AiQuotaPolicyVo[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const keyword = ref('');
const draft = ref<AiQuotaPolicyBo>();
const saving = ref(false);

const columns = computed(() => [
  { dataIndex: 'name', key: 'name', title: t('pages.ai-quota.policyName') },
  {
    dataIndex: 'dailyCallLimit',
    key: 'dailyCallLimit',
    title: t('pages.ai-quota.dailyCallLimit'),
    width: 140,
  },
  {
    dataIndex: 'dailyTokenLimit',
    key: 'dailyTokenLimit',
    title: t('pages.ai-quota.dailyTokenLimit'),
    width: 160,
  },
  {
    dataIndex: 'boundCount',
    key: 'boundCount',
    title: t('pages.ai-quota.policyBoundCount'),
    width: 120,
  },
  { key: 'action', title: t('pages.ai-quota.action'), width: 160 },
]);

const pagination = computed(() => ({
  current: pageNum.value,
  pageSize: pageSize.value,
  showSizeChanger: false,
  total: total.value,
}));

const [BasicModal, modalApi] = useVbenModal({
  onClosed: handleClosed,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      draft.value = undefined;
      keyword.value = '';
      pageNum.value = 1;
      await load();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function load() {
  const result = await aiQuotaPolicyPage({
    keyword: keyword.value || undefined,
    pageNum: pageNum.value,
    pageSize: pageSize.value,
  });
  rows.value = result.rows ?? [];
  total.value = result.total ?? 0;
}

function handleTableChange(pager: { current?: number }) {
  pageNum.value = pager.current ?? 1;
  void load();
}

function handleSearch() {
  pageNum.value = 1;
  void load();
}

function startCreate() {
  draft.value = {
    dailyCallLimit: 100,
    dailyTokenLimit: 100_000,
    name: '',
    remark: '',
  };
}

function startEdit(row: AiQuotaPolicyVo) {
  draft.value = {
    dailyCallLimit: row.dailyCallLimit,
    dailyTokenLimit: row.dailyTokenLimit,
    id: row.id,
    name: row.name,
    remark: row.remark ?? '',
  };
}

function cancelEdit() {
  draft.value = undefined;
}

async function save() {
  const current = draft.value;
  if (!current) {
    return;
  }

  if (!current.name?.trim()) {
    window.message?.warning?.(t('pages.ai-quota.policyNameRequired'));
    return;
  }

  const callLimit = Number(current.dailyCallLimit ?? 0);
  const tokenLimit = Number(current.dailyTokenLimit ?? 0);
  if (callLimit <= 0 && tokenLimit <= 0) {
    window.message?.warning?.(t('pages.ai-quota.policyLimitRequired'));
    return;
  }

  try {
    saving.value = true;
    if (current.id) {
      await aiQuotaPolicyUpdate(current);
    } else {
      await aiQuotaPolicyAdd(current);
    }
    draft.value = undefined;
    await load();
    emit('reload');
  } catch (error) {
    console.error(error);
  } finally {
    saving.value = false;
  }
}

function remove(row: AiQuotaPolicyVo) {
  window.modal?.confirm?.({
    content:
      row.boundCount > 0
        ? t('pages.ai-quota.policyDeleteBoundConfirm', {
            count: row.boundCount,
            name: row.name,
          })
        : t('pages.ai-quota.policyDeleteConfirm', { name: row.name }),
    onOk: async () => {
      await aiQuotaPolicyRemove([row.id]);
      await load();
      emit('reload');
    },
    title: t('common.confirmDelete'),
  });
}

function handleClosed() {
  draftsReset();
}

function draftsReset() {
  draft.value = undefined;
  rows.value = [];
  total.value = 0;
}
</script>

<template>
  <BasicModal :title="t('pages.ai-quota.policyTitle')" :width="1000">
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="w-60"
        :placeholder="t('pages.ai-quota.policySearchPlaceholder')"
        @press-enter="handleSearch"
      />
      <Button type="primary" @click="handleSearch">
        {{ t('common.search') }}
      </Button>
      <Button type="primary" @click="startCreate">
        {{ t('pages.ai-quota.policyAdd') }}
      </Button>
    </div>

    <Alert
      v-if="draft"
      class="mb-3"
      :message="
        draft.id
          ? t('pages.ai-quota.policyEditHint')
          : t('pages.ai-quota.policyCreateHint')
      "
      type="info"
    />
    <div
      v-if="draft"
      class="mb-4 grid grid-cols-1 gap-x-4 gap-y-3 rounded border border-solid p-3 md:grid-cols-2"
    >
      <div>
        <div class="mb-1 text-xs">{{ t('pages.ai-quota.policyName') }}</div>
        <Input v-model:value="draft.name" :maxlength="64" />
      </div>
      <div>
        <div class="mb-1 text-xs">{{ t('pages.ai-quota.dailyCallLimit') }}</div>
        <InputNumber
          v-model:value="draft.dailyCallLimit"
          class="w-full"
          :max="100000"
          :min="0"
        />
      </div>
      <div>
        <div class="mb-1 text-xs">
          {{ t('pages.ai-quota.dailyTokenLimit') }}
        </div>
        <InputNumber
          v-model:value="draft.dailyTokenLimit"
          class="w-full"
          :max="100000000"
          :min="0"
        />
      </div>
      <div>
        <div class="mb-1 text-xs">{{ t('pages.ai-quota.remarkLabel') }}</div>
        <Input v-model:value="draft.remark" :maxlength="500" />
      </div>
      <div class="flex gap-2 md:col-span-2">
        <Button :loading="saving" type="primary" @click="save">
          {{ t('common.save') }}
        </Button>
        <Button @click="cancelEdit">{{ t('common.cancel') }}</Button>
      </div>
    </div>

    <Table
      :columns="columns"
      :data-source="rows"
      :pagination="pagination"
      row-key="id"
      size="small"
      @change="handleTableChange"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.key === 'action'">
          <Button type="link" size="small" @click="startEdit(record)">
            {{ t('common.edit') }}
          </Button>
          <Button danger size="small" type="link" @click="remove(record)">
            {{ t('common.delete') }}
          </Button>
        </template>
      </template>
    </Table>
  </BasicModal>
</template>
