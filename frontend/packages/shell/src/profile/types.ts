import type { VNode } from 'vue';

export interface ProfileBinding {
  /** 绑定记录 id */
  id: string;
  /** 第三方平台标识（github/gitee/...） */
  source: string;
  /** 平台展示名 */
  sourceLabel: string;
  /** 已绑定账号展示文案 */
  accountLabel: string;
  /** 绑定时间 */
  createTime?: string;
}

export interface ProfileSummaryItem {
  label: string;
  content: number | string | VNode;
}

export interface ProfileTag {
  label: string;
  color?: string;
}

export interface ProfileSummary {
  avatar?: string;
  /** 展示名称 */
  name: string;
  /** 副标题（部门等） */
  subtitle?: string;
  /** 角色/岗位等标签 */
  tags?: ProfileTag[];
  /** 资料项（账号/邮箱/手机等） */
  items: ProfileSummaryItem[];
}

/**
 * 个人中心数据提供者。
 * 共享骨架只负责展示与交互，资料/绑定/解绑的取数由应用注入。
 */
export interface ProfileProvider {
  loadBindings: () => Promise<ProfileBinding[]>;
  loadSummary: () => Promise<ProfileSummary>;
  unbind?: (id: string) => Promise<void>;
}
