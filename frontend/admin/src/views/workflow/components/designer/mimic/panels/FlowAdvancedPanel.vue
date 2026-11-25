<script setup lang="ts">
import type { ListenerVo, TreeVo } from '@/api/workflow/designer/model';

import type { ListenerRow } from '../../property/property-format';

import { computed, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { listenerList } from '@/api/workflow/designer';
import { downloadByData } from '@/utils/file/download';
import { Button, Tag } from 'antdv-next';

import DesignerCapabilityDialog from '../../designer-capability-dialog.vue';
import ListenerRows from '../../property/listener-rows.vue';
import {
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
} from '../../property/property-format';
import { useFlowEditor } from '../composables/use-flow-editor';
import { serializeDocument } from '../model/serialize';

defineOptions({ name: 'FlowAdvancedPanel' });

const props = withDefaults(
  defineProps<{ categoryList?: TreeVo[]; formPathList?: TreeVo[] }>(),
  {
    categoryList: () => [],
    formPathList: () => [],
  },
);

const editor = useFlowEditor();
const router = useRouter();
const document = editor.document;
const listeners = ref<ListenerVo[]>([]);

const isOnlineForm = computed(() => document.value.formCustom === 'Y');
const boundFormName = computed(() => {
  const id = document.value.formPath;
  if (!id) return '';
  return props.formPathList.find((item) => item.id === id)?.name || id;
});

function openFormLibrary() {
  router.push('/workflow/formCenter/library');
}

function openFormDesigner() {
  const id = document.value.formPath;
  if (!id) return;
  router.push({
    path: '/workflow/formDesign/index',
    query: { id, readonly: editor.disabled ? '1' : '0' },
  });
}

const rows = ref<ListenerRow[]>(
  parseListenerRows(document.value.listenerType, document.value.listenerPath),
);
if (rows.value.length === 0) rows.value = [{}];

const statusText = computed(() => {
  const status = document.value.isPublish;
  if (status === 1) return '已发布';
  if (status === 9) return '已失效';
  return '未发布';
});

watch(
  rows,
  (value) => {
    editor.commit(
      (draft) => {
        draft.listenerType = joinListenerType(value) || undefined;
        draft.listenerPath = joinListenerPath(value) || undefined;
      },
      { historyKey: 'flow.listener' },
    );
  },
  { deep: true },
);

onMounted(async () => {
  try {
    listeners.value = await listenerList();
  } catch {
    listeners.value = [];
  }
});

function downloadJson() {
  const json = JSON.stringify(serializeDocument(document.value), null, 2);
  downloadByData(
    new Blob([json], { type: 'application/json' }),
    `${document.value.flowName || 'flow'}.json`,
  );
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-[720px] flex-col gap-5 px-4 py-6">
    <div class="flex items-center justify-between">
      <h3 class="text-sm font-semibold">高级设置</h3>
      <Tag :color="document.isPublish === 1 ? 'green' : 'default'">
        {{ statusText }}
      </Tag>
    </div>

    <section class="flex flex-col gap-2">
      <span class="text-xs font-medium">流程监听器</span>
      <ListenerRows
        :rows="rows"
        :disabled="editor.disabled"
        :listeners="listeners"
      />
    </section>

    <section class="flex flex-col gap-1">
      <span class="text-xs font-medium">版本信息</span>
      <div class="text-muted-foreground text-xs">
        定义 ID：{{ document.id || '保存后生成' }} · 当前版本：{{
          document.version || '-'
        }}
        · 状态：{{ statusText }}
      </div>
    </section>

    <section class="flex flex-col gap-2">
      <div class="flex items-center justify-between">
        <span class="text-xs font-medium">表单设计</span>
        <Tag :color="isOnlineForm ? 'green' : 'default'">
          {{ isOnlineForm ? '在线表单' : '业务表单' }}
        </Tag>
      </div>
      <div class="text-muted-foreground text-xs">
        <template v-if="isOnlineForm">
          当前绑定在线表单：{{
            boundFormName || '未选择，请到「基础设置」选择'
          }}
        </template>
        <template v-else>
          当前业务表单路径：{{ document.formPath || '未填写' }}
        </template>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <Button
          v-if="isOnlineForm"
          size="small"
          :disabled="!document.formPath"
          @click="openFormDesigner"
        >
          打开表单设计器
        </Button>
        <Button size="small" @click="openFormLibrary">前往表单库</Button>
      </div>
      <div class="text-muted-foreground text-[11px]">
        表单类型在「基础设置」切换；节点级字段权限在对应节点属性中配置。
      </div>
    </section>

    <section class="flex flex-wrap items-center gap-2">
      <span class="text-xs font-medium">快捷操作</span>
      <Button size="small" @click="downloadJson">下载 JSON</Button>
      <DesignerCapabilityDialog />
    </section>
  </div>
</template>
