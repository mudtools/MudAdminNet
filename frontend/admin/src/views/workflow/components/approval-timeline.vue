<script setup lang="tsx">
import type { Flow } from '@/api/workflow/instance/model';
import type { TimelineItemProps, TimelineProps } from 'antdv-next';

import { computed } from 'vue';

import { VbenAvatar } from '@/components';
import { UsergroupAddOutlined } from '@antdv-next/icons';
import { cn } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Avatar, Empty, Timeline } from 'antdv-next';

import ApprovalTimelineItem from './approval-timeline-item.vue';

interface Props {
  list: Flow[];
}

const props = defineProps<Props>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const items = computed<TimelineProps['items']>(() => {
  const { list } = props;
  return list.map((item) => {
    const isMultiplePerson = (item.approver ?? '').split(',').length > 1;

    const result: TimelineItemProps = {
      dot: (
        <div class="relative rounded-full border">
          {isMultiplePerson && (
            <Avatar
              class="bg-primary-400"
              icon={<UsergroupAddOutlined />}
              size={36}
            />
          )}

          {!isMultiplePerson && (
            <VbenAvatar
              alt={
                item.approverName ||
                t('pages.workflow.components.common.system')
              }
              class="bg-primary size-[36px] rounded-full text-white"
              src=""
            />
          )}
          <div
            class={cn(
              'absolute right-[-2px] bottom-0',
              'size-[12px] rounded-full bg-green-500',
              'border-[2px] border-white',
            )}
          ></div>
        </div>
      ),
      content: <ApprovalTimelineItem item={item} />,
    };
    return result;
  });
});
</script>

<template>
  <Timeline
    v-if="list.length > 0"
    :items="items"
    :styles="{
      item: {
        /**
         * 非finish状态hover会有加上primary色 不需要
         */
        '--ant-cmp-steps-item-text-hover-color': 'initial',
        /**
         * 时间线之间的间距 默认12px
         */
        '--ant-padding-sm': '16px',
      },
    }"
  />
  <Empty v-else />
</template>
