<script setup lang="ts">
import type { MarkdownTable } from '../markdown-tables';
import type { AiDocumentSavePayload } from '../types';

import { computed, ref, watch } from 'vue';

import { Alert, Input, Modal, RadioGroup } from 'antdv-next';

const props = defineProps<{
  defaultTitle: string;
  loading?: boolean;
  markdown: string;
  open: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload: AiDocumentSavePayload];
}>();

const title = ref('');
const format = ref<'docx' | 'xlsx'>('docx');

/**
 * 表格抽取走异步 chunk：markdown 解析器体积大，不应进入首包。
 * 自增序号丢弃过期响应，避免快速切换回答时旧结果覆盖新结果。
 */
const tables = ref<MarkdownTable[]>([]);
let tableSeq = 0;
watch(
  () => props.markdown,
  async (markdown) => {
    const seq = ++tableSeq;
    try {
      const { extractMarkdownTables } = await import('../markdown-tables');
      if (seq === tableSeq) {
        tables.value = extractMarkdownTables(markdown);
      }
    } catch {
      // 动态模块加载失败时降级为仅 Word 导出，不阻断保存弹窗
      if (seq === tableSeq) {
        tables.value = [];
      }
    }
  },
  { immediate: true },
);
const busy = computed(() => props.loading === true);

const formatOptions = computed(() => [
  { label: 'Word（docx）', value: 'docx' },
  {
    label: 'Excel（xlsx）',
    value: 'xlsx',
    disabled: tables.value.length === 0,
  },
]);

watch(
  () => props.open,
  (open) => {
    if (!open) {
      return;
    }
    title.value = props.defaultTitle;
    format.value = 'docx';
  },
  { immediate: true },
);

function confirm() {
  const trimmed = title.value.trim();
  if (!trimmed || busy.value) {
    return;
  }
  emit('confirm', {
    format: format.value,
    tables: format.value === 'xlsx' ? tables.value : [],
    title: trimmed,
  });
}
</script>

<template>
  <Modal
    :confirm-loading="loading"
    :open="open"
    cancel-text="取消"
    ok-text="保存为草稿"
    title="保存为文档"
    width="520px"
    @cancel="emit('cancel')"
    @ok="confirm"
  >
    <div class="flex flex-col gap-3 text-sm">
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">标题</span>
        <Input
          v-model:value="title"
          :maxlength="120"
          placeholder="请输入文档标题"
          show-count
        />
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">格式</span>
        <RadioGroup
          v-model:value="format"
          button-style="solid"
          :options="formatOptions"
          option-type="button"
        />
        <span v-if="tables.length === 0" class="text-muted-foreground text-xs">
          本条回答中没有表格，暂不支持导出 Excel。
        </span>
        <span v-else class="text-muted-foreground text-xs">
          检测到 {{ tables.length }} 个表格，导出 Excel 时每个表格一个工作表。
        </span>
      </div>
      <Alert
        message="生成结果为草稿，仅所有者可见；确认内容无误后在文档中心发布。"
        show-icon
        type="info"
      />
    </div>
  </Modal>
</template>
