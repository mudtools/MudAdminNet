/**
 * 图标选择器候选清单（Iconify 名称）。
 *
 * 只列离线集合用到的图标：新增图标后需运行
 * `pnpm generate-offline-icons` 重新生成
 * `packages/ui/src/icons/iconify-offline/offline-icons.ts`，否则图标渲染为空白。
 * 生成脚本会扫描本文件中的字面量，无需在两处重复登记。
 */
export interface IconPickerGroup {
  icons: string[];
  label: string;
}

export const ICON_PICKER_GROUPS: IconPickerGroup[] = [
  {
    label: '文件与文档',
    icons: [
      'mdi:file-outline',
      'mdi:file-document-outline',
      'mdi:file-document-multiple-outline',
      'mdi:file-word-outline',
      'mdi:file-excel-outline',
      'mdi:file-powerpoint-outline',
      'mdi:file-pdf-box',
      'mdi:file-image-outline',
      'mdi:file-music-outline',
      'mdi:file-video-outline',
      'mdi:zip-box-outline',
      'mdi:file-question-outline',
      'mdi:file-tree-outline',
      'mdi:file-cabinet',
      'mdi:briefcase-outline',
    ],
  },
  {
    label: '办公与组织',
    icons: [
      'mdi:folder-outline',
      'mdi:folder-multiple-outline',
      'mdi:folder-open-outline',
      'mdi:archive-outline',
      'mdi:clipboard-text-outline',
      'mdi:calendar-outline',
      'mdi:email-outline',
      'mdi:phone-outline',
      'mdi:account-outline',
      'mdi:account-group-outline',
      'mdi:factory',
      'mdi:truck-outline',
      'mdi:cart-outline',
      'mdi:earth',
      'mdi:map-marker-outline',
    ],
  },
  {
    label: '媒体与内容',
    icons: [
      'mdi:image-outline',
      'mdi:video-outline',
      'mdi:music-note-outline',
      'mdi:play-circle-outline',
      'mdi:camera-outline',
      'mdi:palette-outline',
      'mdi:headphones',
      'mdi:movie-outline',
      'mdi:microphone-outline',
      'mdi:lightbulb-outline',
      'mdi:tag-outline',
      'mdi:bookmark-outline',
      'mdi:star-outline',
      'mdi:heart-outline',
      'mdi:bell-outline',
    ],
  },
  {
    label: '通用与系统',
    icons: [
      'mdi:home-outline',
      'mdi:view-grid-outline',
      'mdi:apps',
      'mdi:menu',
      'mdi:web',
      'mdi:cloud-outline',
      'mdi:database-outline',
      'mdi:server-outline',
      'mdi:shield-outline',
      'mdi:lock-outline',
      'mdi:key-outline',
      'mdi:link-variant',
      'mdi:chart-box-outline',
      'mdi:clock-outline',
      'mdi:settings-outline',
      'mdi:cog-outline',
      'mdi:wrench-outline',
      'mdi:information-outline',
      'mdi:alert-circle-outline',
      'mdi:check-circle-outline',
      'mdi:close-circle-outline',
      'mdi:download-outline',
      'mdi:upload-outline',
      'mdi:pencil-outline',
      'mdi:delete-outline',
      'mdi:magnify',
      'mdi:code-tags',
      'mdi:bug-outline',
    ],
  },
];
