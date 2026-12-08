<!--抄送组件-->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';

import { computed } from 'vue';

import { useVbenModal, VbenAvatar } from '@/components';
import UserSelectModalComponent from '@/components/user-select/user-select-modal.vue';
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

const [UserSelectModal, modalApi] = useVbenModal({
  connectedComponent: UserSelectModalComponent,
});

const userListModel = defineModel<User[]>('userList');

function handleOpen() {
  modalApi.setData({ userList: userListModel.value ?? [] });
  modalApi.open();
}

function handleFinish(userList: User[]) {
  // 清空 直接赋值[]会丢失响应性
  const list = userListModel.value ?? [];
  list.splice(0);
  list.push(...userList);
  emit('finish', userList);
}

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
    <UserSelectModal
      :allow-user-ids="allowUserIds"
      :modal-title="$t('pages.workflow.components.copyComponent.selectCopyTo')"
      @cancel="$emit('cancel')"
      @finish="handleFinish"
    />
  </div>
</template>
