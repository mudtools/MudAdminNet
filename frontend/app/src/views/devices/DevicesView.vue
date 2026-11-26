<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';

import {
  Button,
  Cell,
  CellGroup,
  Dialog,
  Icon,
  Loading,
  Tag,
  Toast,
} from '@/adapters/mobile-ui';
import { ErrorState } from '@/components/ErrorState';
import { PageHeader } from '@/components/PageHeader';
import { getDeviceDescriptor } from '@/native/device';
import type { DeviceDescriptor, UserDevice } from '@/types/mobile';
import { formatDateTime } from '@/utils/format';
import { errorMessage } from '@/utils/errors';
import { useMobileApi, useNetwork, useSession } from '@/utils/inject';
import { mobileConfig } from '@/runtime';

const api = useMobileApi();
const session = useSession();
const network = useNetwork();
const current = ref<DeviceDescriptor | null>(null);
const devices = ref<UserDevice[]>([]);
const loading = ref(false);
const loadError = ref('');
const revoking = ref('');

async function load() {
  if (loading.value) return;
  if (!network.online) {
    loadError.value = '网络已断开，无法加载设备列表。';
    return;
  }
  loading.value = true;
  loadError.value = '';
  try {
    current.value = await getDeviceDescriptor(
      session.deviceId,
      mobileConfig.clientVersion,
    );
    const page = await api.devices();
    devices.value = page.rows;
  } catch (reason) {
    loadError.value = errorMessage(reason);
  } finally {
    loading.value = false;
  }
}

async function revoke(device: UserDevice) {
  if (revoking.value || device.deviceId === session.deviceId) return;
  revoking.value = device.deviceId;
  try {
    await Dialog.confirm({
      message: `确定移除“${device.deviceName}”的登录状态吗？`,
      title: '移除设备',
    });
    await api.revokeDevice(device.deviceId);
    devices.value = devices.value.filter(
      (item) => item.deviceId !== device.deviceId,
    );
    Toast('设备已移除');
  } catch (reason) {
    if (reason !== 'cancel' && reason !== 'close') Toast(errorMessage(reason));
  } finally {
    revoking.value = '';
  }
}

const isCurrent = computed(
  () => (deviceId: string) => deviceId === session.deviceId,
);
onMounted(() => void load());
</script>

<template>
  <div class="devices-page">
    <PageHeader title="登录设备" />
    <div class="device-note">
      <Icon name="shield-o" />
      <p>
        仅可移除其他设备。当前设备用于接收原生推送与安全校验，设备 ID 与 PC
        端完全隔离。
      </p>
    </div>

    <section v-if="current" class="current-device">
      <div class="device-icon"><Icon name="phone-o" size="28" /></div>
      <div>
        <h3>{{ current.deviceName }} <Tag type="primary">当前设备</Tag></h3>
        <p>
          {{ current.osName }} {{ current.osVersion }} · APP
          {{ current.appVersion }}
        </p>
      </div>
    </section>

    <Loading v-if="loading && !devices.length" class="loading">加载中</Loading>
    <ErrorState
      v-else-if="loadError"
      :message="loadError"
      :offline="!network.online"
      @retry="load"
    />
    <CellGroup v-else inset title="已登录设备">
      <Cell
        v-for="device in devices"
        :key="device.deviceId"
        center
        :label="`最近活跃：${formatDateTime(device.lastActiveTime)}`"
      >
        <template #title>
          <div class="device-title">
            <strong>{{ device.deviceName }}</strong
            ><Tag v-if="isCurrent(device.deviceId)" type="primary">当前</Tag>
          </div>
          <span class="device-os"
            >{{ device.osName }} {{ device.osVersion }} ·
            {{ device.clientId }}</span
          >
        </template>
        <template #right-icon>
          <Button
            v-if="!isCurrent(device.deviceId)"
            :loading="revoking === device.deviceId"
            size="small"
            type="danger"
            @click="revoke(device)"
            >移除</Button
          >
        </template>
      </Cell>
    </CellGroup>
    <p v-if="!loading && !loadError && !devices.length" class="empty-text">
      暂无设备记录
    </p>
  </div>
</template>

<style scoped>
.devices-page {
  min-height: 100vh;
}
.device-note {
  align-items: flex-start;
  background: #edf5ff;
  color: #47648a;
  display: flex;
  font-size: 12px;
  gap: 8px;
  line-height: 1.6;
  padding: 12px 16px;
}
.device-note p {
  margin: 0;
}
.current-device {
  align-items: center;
  background: #fff;
  display: flex;
  gap: 12px;
  margin-top: 12px;
  padding: 18px 16px;
}
.device-icon {
  align-items: center;
  background: #edf5ff;
  border-radius: 10px;
  color: var(--van-primary-color);
  display: flex;
  height: 48px;
  justify-content: center;
  width: 48px;
}
.current-device h3 {
  align-items: center;
  display: flex;
  font-size: 15px;
  gap: 8px;
  margin: 0 0 5px;
}
.current-device p {
  color: var(--van-text-color-2);
  font-size: 11px;
  margin: 0;
}
.loading {
  color: var(--van-text-color-2);
  display: block;
  font-size: 13px;
  padding: 60px;
  text-align: center;
}
.device-title {
  align-items: center;
  display: flex;
  gap: 8px;
}
.device-title strong {
  font-size: 14px;
}
.device-os {
  color: var(--van-text-color-2);
  display: block;
  font-size: 10px;
  margin-top: 5px;
}
.empty-text {
  color: var(--van-text-color-3);
  font-size: 12px;
  padding: 28px;
  text-align: center;
}
</style>
