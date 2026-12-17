<!--抄送组件-->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { SelectorItem } from '@mud/selectors';

import { computed, ref, watch } from 'vue';

import { VbenAvatar } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { SelectorDialog } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Avatar, AvatarGroup, Tooltip } from 'antdv-next';

defineOptions({
  name: 'CopyComponent',
  inheritAttrs: false,
});

const props = withDefaults(
  defineProps<{ allowUserIds?: string; ellipseNumber?: number }>(),
  {
    /**
     * 最大显示的头像数量 超过显示为省略号头像
     */
    ellipseNumber: 3,
    /**
     * 允许选择允许选择的人员ID 会当做参数拼接在uselist接口
     */
    allowUserIds: '',
  },
);

const emit = defineEmits<{ cancel: []; finish: [User[]] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const userSource = createUserSelectorSource();
const open = ref(false);
/** 打开弹窗时带入已选人员，避免每次重新挑一遍 */
const initialKeys = ref<string[]>([]);
/** 是否由「确定」触发关闭，决定关闭时是否派发 cancel */
let confirmed = false;

const userListModel = defineModel<User[]>('userList');

const allowKeys = computed(() =>
  props.allowUserIds ? props.allowUserIds.split(',').filter(Boolean) : [],
);

function handleOpen() {
  initialKeys.value = (userListModel.value ?? []).map((user) =>
    String(user.userId),
  );
  open.value = true;
}

function handleFinish(items: SelectorItem[]) {
  const list = items
    .map((item) => item.raw as undefined | User)
    .filter((user): user is User => Boolean(user));
  confirmed = true;
  open.value = false;
  // 清空 直接赋值[]会丢失响应性
  const current = userListModel.value ?? [];
  current.splice(0);
  current.push(...list);
  emit('finish', list);
}

watch(open, (value) => {
  if (value) {
    return;
  }
  if (!confirmed) {
    emit('cancel');
  }
  confirmed = false;
});

const displayedList = computed(() => {
  return (userListModel.value ?? []).slice(0, props.ellipseNumber);
});
</script>

<template>
  <div class="flex items-center gap-2">
    <AvatarGroup v-if="(userListModel ?? []).length > 0">
      <Tooltip
        v-for="user in displayedList"
        :key="user.userId"
        :title="user.nickName"
        placement="top"
      >
        <div>
          <VbenAvatar
            :alt="user?.nickName ?? ''"
            class="bg-primary size-[36px] cursor-pointer rounded-full border text-white"
            src=""
          />
        </div>
      </Tooltip>
      <Tooltip
        :title="
          $t('pages.workflow.components.copyComponent.morePeople', {
            count: (userListModel ?? []).length - props.ellipseNumber,
          })
        "
        placement="top"
      >
        <Avatar
          v-if="(userListModel ?? []).length > ellipseNumber"
          class="flex size-[36px] cursor-pointer items-center justify-center rounded-full border bg-[gray] text-white"
        >
          +{{ (userListModel ?? []).length - props.ellipseNumber }}
        </Avatar>
      </Tooltip>
    </AvatarGroup>
    <a-button size="small" @click="handleOpen">
      {{ $t('pages.workflow.components.common.selectUser') }}
    </a-button>
    <SelectorDialog
      v-model:open="open"
      :allow-keys="allowKeys"
      :columns="userSelectorColumns(t)"
      :initial-keys="initialKeys"
      :labels="userSelectorLabels(t)"
      mode="multiple"
      :source="userSource"
      :status-options="userStatusOptions(t)"
      :title="$t('pages.workflow.components.copyComponent.selectCopyTo')"
      @finish="handleFinish"
    />
  </div>
</template>
