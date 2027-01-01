import type { Component } from 'vue';

export interface CardActionItem {
  key: string;
  label: string;
  icon?: Component;
  danger?: boolean;
  disabled?: boolean;
  loading?: boolean;
  hidden?: boolean;
  /** 有值时点击先弹确认弹窗，确认后才执行 onClick */
  confirmTitle?: string;
  /** 确认弹窗正文，缺省复用 confirmTitle */
  confirmContent?: string;
  onClick: () => Promise<void> | void;
}
