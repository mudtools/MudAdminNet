<script setup lang="ts">
import type { DeviceDescriptor, UserDevice } from '@/types/mobile';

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
import { mobileConfig } from '@/runtime';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useMobileApi, useNetwork, useSession } from '@/utils/inject';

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
  display: flex;
  gap: 8px;
  align-items: flex-start;
  padding: 12px 16px;
  font-size: 12px;
  line-height: 1.6;
  color: #47648a;
  background: #edf5ff;
}

.device-note p {
  margin: 0;
}

.current-device {
  display: flex;
  gap: 12px;
  align-items: center;
  padding: 18px 16px;
  margin-top: 12px;
  background: #fff;
}

.device-icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 48px;
  height: 48px;
  color: var(--van-primary-color);
  background: #edf5ff;
  border-radius: 10px;
}

.current-device h3 {
  display: flex;
  gap: 8px;
  align-items: center;
  margin: 0 0 5px;
  font-size: 15px;
}

.current-device p {
  margin: 0;
  font-size: 11px;
  color: var(--van-text-color-2);
}

.loading {
  display: block;
  padding: 60px;
  font-size: 13px;
  color: var(--van-text-color-2);
  text-align: center;
}

.device-title {
  display: flex;
  gap: 8px;
  align-items: center;
}

.device-title strong {
  font-size: 14px;
}

.device-os {
  display: block;
  margin-top: 5px;
  font-size: 10px;
  color: var(--van-text-color-2);
}

.empty-text {
  padding: 28px;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}
</style>
