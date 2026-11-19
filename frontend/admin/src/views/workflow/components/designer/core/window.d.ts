// 引擎层与 UI 层共享的 window 全局标志（上游约定，页面壳负责在离开设计器时复原）
interface Window {
  /** 设计态语义色开关：仅设计器页面置 true，预览/业务侧保持 false */
  __WF_FLOW_DESIGN_MODE__?: boolean;
  /** 渲染态只读标志：仿钉钉节点视图据此隐藏编辑/删除/改名控件 */
  __WF_DESIGNER_DISABLED__?: boolean;
  /** 抽屉打开标记：屏蔽画布 resize 与触摸桥接 */
  _markDrawerOpen?: () => void;
  /** 抽屉关闭标记：解除屏蔽并触发移动端画布适配 */
  _markDrawerClosed?: () => void;
  /** 边插入菜单悬浮标记：mouseleave 延迟关闭期间防止菜单被收起 */
  isTooltipHovered?: boolean;
}
