<script setup lang="ts">
import { computed, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  Button,
  Cell,
  CellGroup,
  Dialog,
  Icon,
  Tag,
} from '@/adapters/mobile-ui';
import PageHeader from '@/components/PageHeader.vue';
import { APP_CLIENT_ID } from '@/config';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useNetwork, useSession } from '@/utils/inject';
import { resolveStorageUrl } from '@mud/foundation';

const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const router = useRouter();
const loggingOut = ref(false);

/** 后端本地存储只返回 `/upload/...` 站点路径，原生包与 H5 都需补上 API 基址 */
const avatarSrc = computed(() =>
  resolveStorageUrl(
    session.userInfo?.avatarUrl || session.userInfo?.avatar,
    import.meta.env.VITE_API_BASE_URL || '',
  ),
);

async function logout() {
  if (loggingOut.value) return;
  loggingOut.value = true;
  try {
    await Dialog.confirm({
      message: '确定退出当前移动端账号吗？',
      title: '退出登录',
    });
    await session.logout();
  } catch (reason) {
    if (reason !== 'cancel' && reason !== 'close') {
      Dialog.alert({ message: errorMessage(reason) });
    }
  } finally {
    loggingOut.value = false;
  }
}
</script>

<template>
  <div class="profile-page">
    <PageHeader title="我的" />
    <header class="profile-card">
      <div class="avatar">
        <Icon v-if="!avatarSrc" name="user-o" size="34" /><img
          v-else
          :src="avatarSrc"
          alt="用户头像"
        />
      </div>
      <div class="identity">
        <h2>{{ session.userInfo?.realName || session.userInfo?.username }}</h2>
        <p>{{ session.userInfo?.deptName || '未设置部门' }}</p>
        <div>
          <Tag plain type="primary">{{
            network.source === 'native' ? 'APP' : 'H5'
          }}</Tag
          ><Tag
            v-for="role in session.userInfo?.roles || []"
            :key="role"
            plain
            >{{ role }}</Tag
          >
        </div>
      </div>
    </header>

    <CellGroup inset title="账号与安全">
      <Cell :value="session.userInfo?.phoneNumber || '-'" title="手机号" />
      <Cell :value="session.userInfo?.email || '-'" title="邮箱" />
      <Cell is-link title="登录设备" to="/devices" />
    </CellGroup>

    <CellGroup inset title="应用信息">
      <Cell title="客户端 ID" :value="APP_CLIENT_ID" />
      <Cell title="会话策略" value="独立存储 / 服务端统一失效" />
      <Cell
        title="消息接收"
        :value="network.source === 'native' ? '原生推送' : '消息中心'"
      />
      <Cell
        v-if="network.source === 'native'"
        label="注册失败或权限变更后可重试，站内信始终可用"
        title="原生推送注册"
      >
        <template #right-icon>
          <Button size="small" @click="events.emit('push:retry', undefined)"
            >重试</Button
          >
        </template>
      </Cell>
    </CellGroup>

    <div class="logout-area">
      <Button block :loading="loggingOut" plain type="danger" @click="logout"
        >退出登录</Button
      >
      <button
        class="text-link"
        type="button"
        @click="router.push({ name: 'session-expired' })"
      >
        查看会话过期说明
      </button>
    </div>
  </div>
</template>

<style scoped>
.profile-page {
  min-height: 100vh;
}

.profile-card {
  display: flex;
  gap: 16px;
  align-items: center;
  padding: 26px 20px 34px;
  color: #fff;
  background: linear-gradient(
    135deg,
    var(--mud-color-primary),
    var(--mud-color-primary-gradient-end)
  );
}

.avatar {
  display: flex;
  flex: 0 0 62px;
  align-items: center;
  justify-content: center;
  height: 62px;
  overflow: hidden;
  background: rgb(255 255 255 / 20%);
  border-radius: 50%;
}

.avatar img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.identity h2 {
  margin: 0 0 6px;
  font-size: 21px;
}

.identity p {
  margin: 0 0 8px;
  font-size: 13px;
  opacity: 0.85;
}

.identity :deep(.van-tag) {
  color: #fff;
  background: rgb(255 255 255 / 16%);
  border-color: rgb(255 255 255 / 35%);
}

.logout-area {
  padding: 28px 16px;
}

.text-link {
  display: block;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  margin: 18px auto 0;
  font-size: 12px;
  color: var(--van-text-color-2);
  background: none;
  border: 0;
}
</style>
