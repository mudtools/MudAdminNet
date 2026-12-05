<script setup lang="tsx">
import type { WorkflowListItem } from '@/api/workflow/task/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed } from 'vue';

import { VbenAvatar } from '@/components';
import { renderDict } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Checkbox, Descriptions, Tooltip } from 'antdv-next';

import { getDiffTimeString } from './helper';

type Props = WorkflowListItem & { active: boolean };

const props = withDefaults(
  defineProps<{
    info: Props;
    rowKey?: string;
    /** 批量模式：标题前展示选择框 */
    selectable?: boolean;
    /** 禁止勾选（如在线表单节点必须逐单办理） */
    selectDisabled?: boolean;
    /** 批量模式下的选中态 */
    selected?: boolean;
  }>(),
  {
    rowKey: 'id',
    selectable: false,
    selected: false,
    selectDisabled: false,
  },
);

const emit = defineEmits<{ click: [string]; toggle: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 卡片点击：把行主键（默认 id，流程监控页传 randomId）抛给列表页做选中 */
function handleClick() {
  const idKey = props.rowKey as keyof Props;
  emit('click', String(props.info[idKey] ?? props.info.id));
}

const unread = computed(
  () => 'ccUnread' in props.info && props.info.ccUnread === true,
);

const diffUpdateTimeString = computed(() => {
  return getDiffTimeString(props.info.updateTime ?? '');
});

const items = computed<DescriptionsProps['items']>(() => {
  const { info } = props;
  return [
    {
      content: <div class="font-bold">{info.nodeName}</div>,
      label: t('pages.workflow.components.approvalCard.currentTask'),
    },
    {
      content: formatDateTime(info.createTime ?? undefined) || '-',
      label: t('pages.workflow.components.common.submitTime'),
    },
  ];
});
</script>

<template>
  <div
    :class="{
      'border-primary': info.active,
    }"
    class="relative cursor-pointer rounded-lg border-[1px] border-solid p-3 transition-shadow duration-300 ease-in-out hover:shadow-lg"
    @click.stop="handleClick"
  >
    <span
      v-if="unread"
      class="absolute top-2 right-2 size-2 rounded-full bg-[var(--ant-color-error)]"
      :title="$t('pages.workflow.components.approvalCard.unreadCopy')"
    ></span>
    <Descriptions :column="1" :items="items" size="middle">
      <template #title>
        <span class="inline-flex items-center gap-2">
          <Tooltip
            v-if="selectable && selectDisabled"
            :title="$t('pages.workflow.components.approvalCard.batchDisabled')"
          >
            <span class="inline-flex" @click.stop>
              <Checkbox disabled @click.stop />
            </span>
          </Tooltip>
          <Checkbox
            v-else-if="selectable"
            :checked="selected"
            @change="emit('toggle')"
            @click.stop
          />
          <span>{{ info.businessTitle ?? info.flowName }}</span>
        </span>
      </template>
      <template #extra>
        <component
          :is="renderDict(info.flowStatus ?? '', DictEnum.WF_BUSINESS_STATUS)"
        />
      </template>
    </Descriptions>
    <div class="flex w-full items-center justify-between text-[14px]">
      <div class="flex items-center gap-1 overflow-hidden whitespace-nowrap">
        <VbenAvatar
          :alt="
            info.createByName ||
            $t('pages.workflow.components.approvalCard.user')
          "
          class="bg-primary size-[24px] rounded-full text-[10px] text-white"
          src=""
        />
        <span
          class="overflow-hidden text-ellipsis text-[var(--ant-color-text-tertiary)]"
        >
          {{ info.createByName }}
        </span>
      </div>
      <div class="text-nowrap">
        <Tooltip
          placement="top"
          :title="
            $t('pages.workflow.components.approvalCard.updatedAt', {
              time: formatDateTime(info.updateTime ?? undefined),
            })
          "
        >
          <div
            class="flex items-center gap-1 text-[var(--ant-color-text-tertiary)]"
          >
            <span class="icon-[mdi--clock-outline] size-[16px]"></span>
            <span>
              {{
                $t('pages.workflow.components.approvalCard.updatedAgo', {
                  time: diffUpdateTimeString,
                })
              }}
            </span>
          </div>
        </Tooltip>
      </div>
    </div>
  </div>
</template>

<style lang="scss" scoped>
:deep(.ant-descriptions .ant-descriptions-header) {
  margin-bottom: 12px !important;
}

:deep(.ant-descriptions-item) {
  padding-bottom: 8px !important;
}
</style>
