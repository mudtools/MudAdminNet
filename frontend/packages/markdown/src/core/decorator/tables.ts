/** 给已渲染容器补表格横向滚动容器（重复调用幂等）。 */
const TABLE_WRAP_CLASS = 'mud-md-table-wrap';

export function decorateTables(root: HTMLElement) {
  for (const table of Array.from(root.querySelectorAll('table'))) {
    if (table.parentElement?.classList.contains(TABLE_WRAP_CLASS)) {
      continue;
    }
    const wrapper = root.ownerDocument.createElement('div');
    wrapper.className = TABLE_WRAP_CLASS;
    table.replaceWith(wrapper);
    wrapper.append(table);
  }
}
