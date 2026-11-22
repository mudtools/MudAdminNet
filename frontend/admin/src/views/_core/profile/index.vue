<script setup lang="ts">
import type { UserProfile } from '@/api/system/profile/model';

import { onMounted, onUnmounted, ref } from 'vue';

import { userProfile } from '@/api/system/profile';
import { Page } from '@/components';
import { useAuthStore, useUserStore } from '@/stores';

import { emitter } from './mitt';
import ProfilePanel from './profile-panel.vue';
import SettingPanel from './setting-panel.vue';

const profile = ref<UserProfile>();
async function loadProfile() {
  const resp = await userProfile();
  profile.value = resp;
}

onMounted(loadProfile);

const authStore = useAuthStore();
const userStore = useUserStore();
/**
 * ToDo 接口重复
 */
async function handleUploadFinish() {
  // 重新加载用户信息
  await loadProfile();
  // 更新store
  const userInfo = await authStore.fetchUserInfo({ resetDictCache: false });
  userStore.setUserInfo(userInfo);
}

onMounted(() => emitter.on('updateProfile', loadProfile));
onUnmounted(() => emitter.off('updateProfile'));
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex flex-col gap-[16px] lg:h-full lg:min-h-0 lg:flex-row">
      <!-- 左侧 -->
      <ProfilePanel :profile="profile" @upload-finish="handleUploadFinish" />
      <!-- 右侧 -->
      <SettingPanel
        v-if="profile"
        :profile="profile"
        class="lg:min-h-0 lg:flex-1"
      />
    </div>
  </Page>
</template>
