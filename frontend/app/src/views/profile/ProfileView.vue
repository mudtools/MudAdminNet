<script setup lang="ts">
import { ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  Button,
  Cell,
  CellGroup,
  Dialog,
  Icon,
  Tag,
} from '@/adapters/mobile-ui';
import { PageHeader } from '@/components/PageHeader';
import { APP_CLIENT_ID } from '@/config';
import { errorMessage } from '@/utils/errors';
import { useNetwork, useSession } from '@/utils/inject';

const session = useSession();
const network = useNetwork();
const router = useRouter();
const loggingOut = ref(false);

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
        <Icon
          v-if="!session.userInfo?.avatarUrl && !session.userInfo?.avatar"
          name="user-o"
          size="34"
        /><img
          v-else
          :src="session.userInfo?.avatarUrl || session.userInfo?.avatar"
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
  align-items: center;
  background: linear-gradient(135deg, #1677ff, #4e91ff);
  color: #fff;
  display: flex;
  gap: 16px;
  padding: 26px 20px 34px;
}
.avatar {
  align-items: center;
  background: rgb(255 255 255 / 20%);
  border-radius: 50%;
  display: flex;
  flex: 0 0 62px;
  height: 62px;
  justify-content: center;
  overflow: hidden;
}
.avatar img {
  height: 100%;
  object-fit: cover;
  width: 100%;
}
.identity h2 {
  font-size: 21px;
  margin: 0 0 6px;
}
.identity p {
  font-size: 13px;
  margin: 0 0 8px;
  opacity: 0.85;
}
.identity :deep(.van-tag) {
  background: rgb(255 255 255 / 16%);
  border-color: rgb(255 255 255 / 35%);
  color: #fff;
}
.logout-area {
  padding: 28px 16px;
}
.text-link {
  background: none;
  border: 0;
  color: var(--van-text-color-2);
  display: block;
  font-size: 12px;
  margin: 18px auto 0;
}
</style>
