<script setup lang="ts">
import type { Flow } from '@/api/workflow/instance/model';

import { computed, h, onBeforeUnmount, ref, watch } from 'vue';

import { ossInfo } from '@/api/system/oss';
import { DictTag } from '@/components/dict';
import { getDictOptions } from '@/utils/dict';
import { MessageOutlined, UserOutlined } from '@antdv-next/icons';
import { cn, DictEnum, formatDateTime } from '@mud/foundation';
import { Avatar } from 'antdv-next';

defineOptions({
  name: 'ApprovalTimelineItem',
});

const props = defineProps<{ item: Flow }>();

interface AttachmentInfo {
  ossId: string;
  url: string;
  name: string;
}

/**
 * 处理附件信息
 */
const attachmentInfo = ref<AttachmentInfo[]>([]);
let loadSeq = 0;

async function loadAttachments() {
  const seq = ++loadSeq;
  const ext = props.item.ext;
  if (!ext) {
    attachmentInfo.value = [];
    return;
  }
  try {
    const resp = await ossInfo(ext.split(','));
    if (seq !== loadSeq) return;
    attachmentInfo.value = resp.map((item) => ({
      ossId: item.ossId,
      url: item.url,
      name: item.originalName,
    }));
  } catch {
    if (seq !== loadSeq) return;
    attachmentInfo.value = [];
  }
}

watch(() => props.item.ext, loadAttachments, { immediate: true });
onBeforeUnmount(() => {
  loadSeq++;
});

const approverNames = computed(() =>
  (props.item.approverName ?? '').split(',').filter(Boolean),
);
const isMultiplePerson = computed(() => approverNames.value.length > 1);

const flowStatusOptions = getDictOptions(DictEnum.WF_TASK_STATUS);
</script>

<template>
  <div>
    <div :class="cn('mb-5 ml-2 flex flex-col gap-1', 'mt-[-8px]')">
      <div class="flex items-center gap-1">
        <div class="font-bold">{{ item.nodeName }}</div>
        <DictTag
          :value="item.flowTaskStatus ?? item.flowStatus ?? ''"
          :dicts="flowStatusOptions"
        />
      </div>

      <div :class="cn('mt-2 flex flex-wrap gap-2')" v-if="isMultiplePerson">
        <!-- 如果昵称中带, 这里的处理是不准确的 -->
        <div
          :class="cn('bg-foreground/5 flex items-center rounded-full', 'p-1')"
          v-for="(name, index) in approverNames"
          :key="index"
        >
          <Avatar
            class="bg-primary-400 flex items-center justify-center"
            :size="24"
            :icon="h(UserOutlined)"
          />
          <span class="px-1">{{ name }}</span>
        </div>
      </div>
      <div v-else>
        {{ item.approverName || $t('pages.workflow.components.common.system') }}
      </div>

      <div>{{ formatDateTime(item.updateTime ?? undefined) }}</div>
      <div
        v-if="item.message"
        class="rounded-lg border px-3 py-1"
        :class="cn('flex gap-2')"
      >
        <MessageOutlined />
        <div class="text-foreground/75 break-all">{{ item.message }}</div>
      </div>
      <div v-if="attachmentInfo.length > 0" class="flex flex-wrap gap-4">
        <!-- 这里下载的文件名不是原始文件名 -->
        <a
          v-for="attachment in attachmentInfo"
          :key="attachment.ossId"
          :href="attachment.url"
          class="text-primary"
          rel="noopener"
          target="_blank"
        >
          <div class="flex items-center gap-1">
            <span class="icon-[mingcute--attachment-line] size-[18px]"></span>
            <span>{{ attachment.name }}</span>
          </div>
        </a>
      </div>
    </div>
  </div>
</template>
