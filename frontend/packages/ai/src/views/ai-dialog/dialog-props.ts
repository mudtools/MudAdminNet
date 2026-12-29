import type { ID } from '@mud/contracts';
import type { AiAgentBasicConfig } from '@mud/contracts/ai';

import type { AiDialogPlatform } from '../types';

/**
 * 共享对话壳的公开 props（名称 / 类型 / 默认值与原 ai-dialog.vue 完全一致）。
 * 抽到独立模块是为了让组合式函数与壳共用同一份类型，避免两边漂移。
 */
export interface AiDialogProps {
  /** 嵌入式形态（抽屉/面板内使用）：由外层控制高度，不再假设整页布局 */
  embedded?: boolean;
  /** 首屏是否先展示智能体卡片墙（多智能体时默认开启） */
  enableAgentPicker?: boolean;
  /** 外部深链指定的智能体；命中可用列表时优先选中并跳过卡片墙 */
  initialAgentId?: ID | null;
  /**
   * 外部深链预置的对话上下文：写入输入草稿，由用户确认后再发送。
   * 用于调度中心等场景携带任务/日志事实跳转进入。
   */
  initialPrompt?: null | string;
  /**
   * 库内问答：锁定单个知识库作用域。
   * 提供后忽略 `initialAgentId`（两者互斥，同传会被服务端拒绝）。
   */
  knowledgeBaseId?: ID | null;
  /** 锁定智能体切换：预览调试等场景下禁止在面板内换智能体，避免与预览作用域错配 */
  lockAgent?: boolean;
  /** 预览紧凑模式：精简头部/空态/输入区提示，供窄侧栏或弹窗试跑使用 */
  previewCompact?: boolean;
  platform: AiDialogPlatform;
  /**
   * 草稿预览时的基础交互配置（开场白/背景图/快捷指令/推荐问题）：
   * 面板未选中真实智能体，这些展示项必须由草稿配置提供，否则会回退成默认智能体的旧值。
   */
  previewAgentBasic?: AiAgentBasicConfig | null;
  /**
   * 草稿预览：非空即用该草稿版本配置试聊（不落会话/不记用量），
   * 由平台适配层把请求切到预览端点。
   */
  previewAgentVersionId?: ID | null;
  /** 当前库名：仅用于面板顶部标识「仅检索本库」 */
  scopeName?: string;
  /** 是否展示历史会话侧栏（库内问答面板默认不展示） */
  showSessionSidebar?: boolean;
}
