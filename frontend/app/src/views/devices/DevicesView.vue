<script setup lang="ts">
import type { DeviceDescriptor, OnlineDevice } from '@/types/mobile';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { Button, Dialog, Icon, showToast, Tag } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { APP_VERSION } from '@/config';
import { $t as t } from '@/locales';
import { getDeviceDescriptor } from '@/native/device';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useSession,
} from '@/utils/inject';

const api = useMobileApi();
const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const current = ref<DeviceDescriptor | null>(null);
const devices = ref<OnlineDevice[]>([]);
const loading = ref(false);
const refreshing = ref(false);
const loadError = ref('');
const revoking = ref('');

/**
 * 当前设备判定以服务端 isCurrent 为准（按 userId + deviceId 聚合，同一设备重复登录也能命中）。
 * 旧服务端没有该字段时退回设备 ID，再退回令牌，保证页面不出现「可撤销自己」的入口。
 */
function isCurrentDevice(device: OnlineDevice) {
  if (typeof device.isCurrent === 'boolean') return device.isCurrent;
  if (device.deviceId) return device.deviceId === session.deviceId;
  return device.tokenId === session.currentTokenId;
}

function deviceMeta(device: OnlineDevice) {
  return [device.browser || device.deviceType, device.os, device.clientKey]
    .filter(Boolean)
    .join(' · ');
}

async function load() {
  if (loading.value) return;
  if (!network.online) {
    loadError.value = t('pages.app.devices.offlineLoadError');
    refreshing.value = false;
    return;
  }
  loading.value = true;
  loadError.value = '';
  try {
    const page = await api.devices();
    devices.value = page.rows;
  } catch (reason) {
    loadError.value = errorMessage(reason);
  } finally {
    loading.value = false;
    refreshing.value = false;
  }
  try {
    current.value = await getDeviceDescriptor(session.deviceId, APP_VERSION);
  } catch {
    // 原生设备信息只用于展示本机卡片，取不到时不影响设备列表与撤销。
  }
}

async function revoke(device: OnlineDevice) {
  if (revoking.value || isCurrentDevice(device)) return;
  revoking.value = device.tokenId;
  try {
    await Dialog.confirm({
      message: t('pages.app.devices.revokeConfirm', {
        name: device.userName,
      }),
      title: t('pages.app.devices.revokeTitle'),
    });
    await api.revokeDevice(device.tokenId);
    devices.value = devices.value.filter(
      (item) => item.tokenId !== device.tokenId,
    );
    showToast(t('pages.app.devices.revoked'));
  } catch (reason) {
    if (reason !== 'cancel' && reason !== 'close') {
      showToast(errorMessage(reason));
    }
  } finally {
    revoking.value = '';
  }
}

const removeResume = events.on('app:resume', () => void load());
onMounted(() => void load());
onBeforeUnmount(removeResume);
</script>

<template>
  <MudPage back :title="t('pages.app.devices.title')">
    <div class="device-note">
      <Icon name="shield-o" />
      <p>{{ t('pages.app.devices.note') }}</p>
    </div>

    <div class="device-body">
      <MudCard v-if="current" elevated :title="t('pages.app.devices.current')">
        <template #extra>
          <Tag type="primary">{{ t('pages.app.devices.currentDevice') }}</Tag>
        </template>
        <div class="current-device">
          <span class="current-device__icon">
            <Icon name="phone-o" size="24" />
          </span>
          <div>
            <p class="current-device__name">{{ current.deviceName }}</p>
            <p class="current-device__meta">
              {{ current.osName }} {{ current.osVersion }} · APP
              {{ current.appVersion }}
            </p>
          </div>
        </div>
      </MudCard>

      <MudPullRefresh
        v-model:loading="refreshing"
        :disabled="!network.online"
        @refresh="load"
      >
        <MudSkeleton v-if="loading && !devices.length" :rows="3" avatar />
        <MudErrorState
          v-else-if="loadError && !devices.length"
          :message="loadError"
          :offline="!network.online"
          @retry="load"
        />
        <MudEmptyState
          v-else-if="!devices.length"
          :description="t('pages.app.devices.emptyDescription')"
          icon="desktop-o"
          :title="t('pages.app.devices.emptyTitle')"
        />
        <MudCard
          v-else
          :title="t('pages.app.devices.listTitle')"
          :subtitle="
            t('pages.app.devices.listSubtitle', { count: devices.length })
          "
        >
          <ul class="device-list">
            <li
              v-for="device in devices"
              :key="device.tokenId"
              class="device-item"
            >
              <div class="device-item__main">
                <p class="device-item__title">
                  {{ device.userName }}
                  <Tag v-if="isCurrentDevice(device)" type="primary">
                    {{ t('pages.app.devices.currentTag') }}
                  </Tag>
                </p>
                <p class="device-item__meta">{{ deviceMeta(device) }}</p>
                <p class="device-item__time">
                  {{
                    t('pages.app.devices.loginTime', {
                      time: formatDateTime(device.loginTime),
                    })
                  }}<template v-if="device.loginLocation || device.ipaddr">
                    · {{ device.loginLocation || device.ipaddr }}
                  </template>
                </p>
              </div>
              <Button
                v-if="!isCurrentDevice(device)"
                :aria-label="
                  t('pages.app.devices.removeAria', { name: device.userName })
                "
                :loading="revoking === device.tokenId"
                plain
                size="small"
                type="danger"
                @click="revoke(device)"
              >
                {{ t('pages.app.devices.remove') }}
              </Button>
            </li>
          </ul>
        </MudCard>
      </MudPullRefresh>
    </div>
  </MudPage>
</template>

<style scoped>
.device-note {
  display: flex;
  gap: var(--mud-space-2);
  align-items: flex-start;
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-primary-soft);
}

.device-note p {
  margin: 0;
}

.device-body {
  display: grid;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
}

.current-device {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
}

.current-device__icon {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-lg);
}

.current-device__name {
  margin: 0;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text);
}

.current-device__meta {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.device-list {
  display: grid;
  gap: var(--mud-space-3);
  padding: 0;
  margin: 0;
  list-style: none;
}

.device-item {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: space-between;
}

.device-item + .device-item {
  padding-top: var(--mud-space-3);
  border-top: 1px solid var(--mud-color-border);
}

.device-item__main {
  display: grid;
  gap: 2px;
  min-width: 0;
}

.device-item__title {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  margin: 0;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text);
}

.device-item__meta,
.device-item__time {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}
</style>
