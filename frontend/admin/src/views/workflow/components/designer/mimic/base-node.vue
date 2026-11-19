<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue';

import { handlerFeedback } from '@/api/workflow/designer';
import { EditOutlined } from '@antdv-next/icons';
import { Input } from 'antdv-next';

defineOptions({ name: 'MimicBaseNode' });

const props = withDefaults(
  defineProps<{
    /** 实例进度图状态色（有值=运行态） */
    chartStatusColor?: any[];
    fill?: string;
    /** 办理人权限标识（@@ 分隔） */
    permissionFlag?: string;
    /** 节点状态（1=在办，虚线边框） */
    status?: null | number;
    stroke?: string;
    /** 节点文本（节点名） */
    text?: string;
    type?: string;
  }>(),
  {
    chartStatusColor: () => [],
    fill: '',
    permissionFlag: '',
    status: null,
    stroke: '',
    text: '',
    type: '',
  },
);

const emit = defineEmits<{
  (e: 'deleteNode'): void;
  (e: 'editNode'): void;
  (e: 'updateNodeName', nodeName: string): void;
}>();

const nodeName = ref('发起人');
const handler = ref('所有人');
const editingNodeName = ref(false);
const nameInputRef = ref<InstanceType<typeof Input>>();

const isRuntime = computed(() => props.chartStatusColor.length > 0);
/** 渲染态只读（预览/已发布）：隐藏编辑/删除/改名控件 */
const canEdit = computed(
  () => !isRuntime.value && !window.__WF_DESIGNER_DISABLED__,
);

const baseNodeStyle = computed(() => {
  if (isRuntime.value) {
    return {
      border: `${props.status === 1 ? '2px dashed' : '1px solid'} ${props.stroke || 'rgb(166,178,189)'}`,
    };
  }
  return { background: 'var(--wf-bg-white, #fff)' };
});

/** 设计态头部按节点类型着色：开始=绿 / 结束=红 / 其余审批=蓝 */
const headerGradient: Record<string, string> = {
  start: 'linear-gradient(135deg, #67c23a 0%, #5daf34 100%)',
  end: 'linear-gradient(135deg, #f56c6c 0%, #e85c5c 100%)',
};

const topSectionStyle = computed(() => {
  if (isRuntime.value) {
    return { backgroundColor: props.stroke || 'rgb(166,178,189)' };
  }
  return {
    background:
      headerGradient[props.type] ??
      'linear-gradient(135deg, #409eff 0%, #2b7de9 100%)',
  };
});

watch(
  () => props.text,
  (value) => {
    if (value) nodeName.value = value;
  },
  { immediate: true },
);

watch(
  () => props.permissionFlag,
  async (value) => {
    if (value) {
      const rows = await handlerFeedback(value.split('@@').filter(Boolean));
      handler.value =
        rows
          .map((row) => row.handlerName)
          .filter(Boolean)
          .join('、') || '所有人';
    } else {
      handler.value = '所有人';
    }
  },
  { immediate: true },
);

async function editNodeName() {
  if (!canEdit.value) return;
  editingNodeName.value = true;
  await nextTick();
  (nameInputRef.value as unknown as { focus?: () => void })?.focus?.();
}

function saveNodeName() {
  if (!canEdit.value) return;
  editingNodeName.value = false;
  emit('updateNodeName', nodeName.value);
}

/** v-click-outside：点击卡片外取消改名 */
function handleLeave() {
  editingNodeName.value = false;
}
</script>

<template>
  <div
    :style="baseNodeStyle"
    class="h-[80px] w-full overflow-hidden rounded-[10px] bg-[var(--wf-bg-white,#fff)] shadow-[0_6px_18px_rgba(0,0,0,0.10),0_1px_4px_rgba(0,0,0,0.05)]"
  >
    <div
      v-click-outside="handleLeave"
      :style="topSectionStyle"
      class="relative flex h-[25px] items-center px-2.5 text-[13px] text-white"
    >
      <span
        v-show="!editingNodeName"
        class="flex min-w-0 cursor-pointer items-center gap-1"
        @click="editNodeName"
      >
        <span class="truncate">{{ nodeName }}</span>
        <EditOutlined v-show="canEdit" class="shrink-0 text-xs" />
      </span>
      <Input
        v-show="editingNodeName"
        ref="nameInputRef"
        v-model:value="nodeName"
        size="small"
        class="h-[22px] flex-1 text-xs"
        @blur="saveNodeName"
        @press-enter="saveNodeName"
      />
      <span
        v-show="type === 'between' && canEdit"
        class="absolute top-1/2 right-2 -translate-y-1/2 cursor-pointer"
        @click.stop="emit('deleteNode')"
      >
        ✕
      </span>
    </div>
    <div
      class="h-[calc(100%-25px)] cursor-pointer truncate px-2.5 py-2 text-sm text-[var(--wf-text-primary,#333)]"
      :title="handler"
      @click="emit('editNode')"
    >
      {{ handler }}
    </div>
  </div>
</template>
