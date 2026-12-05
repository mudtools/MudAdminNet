<script setup lang="ts">
import type { Recordable } from '@/types';
import type { Key } from 'antdv-next/dist/table/interface';

import type { Component } from 'vue';

import { onMounted, onUpdated, ref } from 'vue';

import { previewCode } from '@/api/tool/gen';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Alert, Skeleton, Tree } from 'antdv-next';
import Prism from 'prismjs';

import { defaultFileIcon, defaultFolderIcon, iconMap } from './data';

import 'prismjs/plugins/toolbar/prism-toolbar.min.js';
import 'prismjs/plugins/copy-to-clipboard/prism-copy-to-clipboard.min.js';
import 'prismjs/plugins/line-numbers/prism-line-numbers.min.js';

import 'prismjs/plugins/toolbar/prism-toolbar.min.css';
import 'prismjs/plugins/line-numbers/prism-line-numbers.min.css';
import 'prismjs/themes/prism-okaidia.min.css';

interface TreeNode {
  children: TreeNode[];
  title: string;
  key: string;
  icon: Component; // 树左边图标
}

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const treeData = ref<TreeNode[]>([]);
/** modal标题 */
const modalTitle = ref(t('pages.tool.gen.codePreview'));
/** 代码内容 */
const codeContent = ref(t('pages.tool.gen.codePreviewHint'));
/** code */
const currentCodeData = ref<null | Recordable<any>>(null);

const [BasicModal, modalApi] = useVbenModal({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      handleClose();
      return null;
    }
    modalApi.modalLoading(true);

    const { tableId } = modalApi.getData() as { tableId: string };
    const data = await previewCode(tableId);
    currentCodeData.value = data;
    const tree = convertToTree(Object.keys(data));
    treeData.value = tree;

    modalApi.modalLoading(false);
  },
});

/**
 * 文件路径数组转树结构
 * @param paths 文件路径数组
 */
function convertToTree(paths: string[]): TreeNode[] {
  const tree: TreeNode[] = [];

  for (const path of paths) {
    const segments = path.split('/');
    let currentNode = tree;
    let currentPath = '';

    for (let i = 0; i < segments.length; i++) {
      const segment = segments[i];
      currentPath += `${segment}`;
      if (i !== segments.length - 1) {
        currentPath += '/';
      }

      const existingNode = currentNode.find((node) => node.title === segment);

      if (existingNode) {
        currentNode = existingNode.children || [];
      } else {
        const title = (segment ?? '').replace('.vm', '');
        const newNode: TreeNode = {
          icon: findIcon(currentPath),
          key: currentPath,
          title,
          children: [],
        };
        currentNode.push(newNode);
        currentNode = newNode.children;
      }
    }
  }

  return tree;
}

function findIcon(path: string) {
  if (path.endsWith('.ftl')) {
    const realPath = path.slice(0, -4);
    // 是否为指定拓展名
    const icon = iconMap.find((item) => realPath.endsWith(item.key));
    if (icon) {
      return icon.value;
    }
    return defaultFileIcon;
  }
  // 其他的为文件夹
  return defaultFolderIcon;
}

function handleSelect(selectedKeys: Key[]) {
  const [currentFile = ''] = selectedKeys as string[];
  if (!currentCodeData.value) {
    return;
  }
  const currentCode =
    currentCodeData.value[currentFile as keyof typeof currentCodeData.value];
  if (currentCode) {
    // 内容
    codeContent.value = currentCode;
    // 修改标题
    modalTitle.value = t('pages.tool.gen.codePreviewTitle', {
      name: currentFile.replace('.ftl', ''),
    });
  }

  Prism.highlightAll();
}

function handleClose() {
  currentCodeData.value = null;
  codeContent.value = t('pages.tool.gen.codePreviewHint');
  modalTitle.value = t('pages.tool.gen.codePreview');
}

onUpdated(async () => {
  Prism.highlightAll();
});

onMounted(async () => {
  Prism.highlightAll();
});
</script>

<template>
  <BasicModal
    :footer="false"
    :fullscreen="true"
    :fullscreen-button="false"
    :title="modalTitle"
  >
    <div v-if="currentCodeData" class="flex gap-[8px]">
      <div class="h-[calc(100vh-80px)] w-[360px] overflow-y-scroll p-2">
        <Alert
          type="warning"
          class="!mb-2"
          show-icon
          closable
          :message="$t('pages.tool.gen.codePreviewNotice')"
        />
        <Tree
          v-if="treeData.length > 0"
          :show-line="{ showLeafIcon: false }"
          :tree-data="treeData"
          :virtual="false"
          default-expand-all
          @select="handleSelect"
        >
          <template #titleRender="{ title, icon }">
            <div class="flex items-center gap-[16px]">
              <component :is="icon" />
              <span>{{ title }}</span>
            </div>
          </template>
        </Tree>
      </div>
      <div class="w-[calc(100vw-360px)]">
        <!--<pre><code>{{模板文本}} 不许换行格式化，否则行号错位-->
        <pre
          class="line-numbers h-[calc(100vh-80px)]"
          :data-prismjs-copy="$t('pages.tool.gen.copyCode')"
        ><code class="language-javascript">{{codeContent}}</code>
        </pre>
      </div>
    </div>
    <Skeleton v-if="!currentCodeData" active />
  </BasicModal>
</template>

<style lang="scss" scoped></style>
