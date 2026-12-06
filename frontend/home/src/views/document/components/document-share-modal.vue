<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { computed, h, ref } from 'vue';

import { documentApi } from '@/api/document';
import { resolveShareBaseUrl } from '@/config';
import { CopyOutlined, ShareAltOutlined } from '@antdv-next/icons';
import { buildShareUrl } from '@mud/documents/share';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Input,
  InputNumber,
  message,
  Modal,
  Space,
  TypographyText,
} from 'antdv-next';
import dayjs from 'dayjs';

const props = defineProps<{
  open: boolean;
  policy?: DocumentPolicy;
  record?: DocumentItem;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const submitting = ref(false);
const password = ref('');
const maxVisit = ref<null | number>(null);
const expireDays = ref<null | number>(null);
const createdLink = ref('');

const defaultDays = computed(() => props.policy?.shareDefaultExpireDays ?? 7);
const maxDays = computed(() => props.policy?.shareMaxExpireDays ?? 365);

function reset() {
  password.value = '';
  maxVisit.value = null;
  expireDays.value = defaultDays.value;
  createdLink.value = '';
}

function close() {
  emit('update:open', false);
}

async function submit() {
  if (!props.record) {
    return;
  }
  const days = expireDays.value ?? defaultDays.value;
  if (days < 1 || days > maxDays.value) {
    message.warning(
      t('pages.home.document.share.expireRange', { max: maxDays.value }),
    );
    return;
  }

  submitting.value = true;
  try {
    const created = await documentApi.documentShareCreate({
      documentId: props.record.id,
      expireTime: dayjs().add(days, 'day').toISOString(),
      maxVisit:
        maxVisit.value && maxVisit.value > 0 ? String(maxVisit.value) : null,
      password: password.value.trim() || null,
    });
    createdLink.value = buildShareUrl(
      resolveShareBaseUrl(window.location.origin),
      created.shareCode,
    );
    message.success(t('pages.home.document.share.created'));
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.home.document.share.createFailed'),
    );
  } finally {
    submitting.value = false;
  }
}

async function copyLink() {
  try {
    await navigator.clipboard.writeText(createdLink.value);
    message.success(t('pages.home.document.share.linkCopied'));
  } catch {
    message.error(t('pages.home.document.share.copyFailed'));
  }
}

function handleOpenChange(value: boolean) {
  if (value) {
    reset();
  }
  emit('update:open', value);
}
</script>

<template>
  <Modal
    :confirm-loading="submitting"
    :open="open"
    :title="$t('pages.home.document.share.title', { name: record?.name ?? '' })"
    :ok-text="$t('pages.home.document.share.create')"
    width="520px"
    @cancel="close"
    @ok="submit"
    @update:open="handleOpenChange"
  >
    <div v-if="createdLink" class="space-y-3">
      <TypographyText type="secondary">
        {{ $t('pages.home.document.share.generatedHint') }}
      </TypographyText>
      <Input :value="createdLink" readonly>
        <template #suffix>
          <Button type="link" @click="copyLink">
            <template #icon><CopyOutlined /></template>
            {{ $t('pages.home.document.share.copy') }}
          </Button>
        </template>
      </Input>
    </div>
    <div v-else class="space-y-4">
      <div>
        <div class="mb-1 text-sm">
          {{ $t('pages.home.document.share.expireDays') }}
        </div>
        <InputNumber
          v-model:value="expireDays"
          :max="maxDays"
          :min="1"
          class="w-full"
          :placeholder="$t('pages.home.document.share.expirePlaceholder')"
        />
      </div>
      <div>
        <div class="mb-1 text-sm">
          {{ $t('pages.home.document.share.password') }}
        </div>
        <Input
          v-model:value="password"
          allow-clear
          :placeholder="$t('pages.home.document.share.passwordPlaceholder')"
        />
      </div>
      <div>
        <div class="mb-1 text-sm">
          {{ $t('pages.home.document.share.maxVisit') }}
        </div>
        <InputNumber
          v-model:value="maxVisit"
          :min="1"
          class="w-full"
          :placeholder="$t('pages.home.document.share.maxVisitPlaceholder')"
        />
      </div>
      <TypographyText type="secondary">
        {{ $t('pages.home.document.share.invalidateHint') }}
      </TypographyText>
    </div>
    <template #footer>
      <Space>
        <Button @click="close">
          {{ $t('pages.home.document.share.close') }}
        </Button>
        <Button
          v-if="createdLink"
          :icon="h(CopyOutlined)"
          type="primary"
          @click="copyLink"
        >
          {{ $t('pages.home.document.share.copyLink') }}
        </Button>
        <Button
          v-else
          :icon="h(ShareAltOutlined)"
          :loading="submitting"
          type="primary"
          @click="submit"
        >
          {{ $t('pages.home.document.share.create') }}
        </Button>
      </Space>
    </template>
  </Modal>
</template>
