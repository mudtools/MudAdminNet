/**
 * If the node is holding inside a form, return the form element,
 * otherwise return the parent node of the given element or
 * the document body if the element is not provided.
 */
export function getPopupContainer(node?: HTMLElement): HTMLElement {
  return (
    node?.closest('form') ?? (node?.parentNode as HTMLElement) ?? document.body
  );
}

/**
 * 弹层挂到 document.body。
 * 模态框内容区可滚动时，挂在 form 上的弹层会被内容区裁掉（长列表/长树的下半部分
 * 被切掉、最后一行错位）；挂 body 后可完整展示，antd 会在滚动/尺寸变化时重新对齐。
 */
export function getBodyPopupContainer(): HTMLElement {
  return document.body;
}
