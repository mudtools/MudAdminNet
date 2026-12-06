/**
 * 渲染结果装饰：代码块复制按钮 + 表格横向滚动容器。
 *
 * 只做 DOM 增强，不改变 Markdown 语义；重复调用是幂等的
 * （已有复制按钮的代码块、已包好滚动容器的表格会被跳过）。
 */
const COPY_CLASS = 'mud-md-copy';
const TABLE_WRAP_CLASS = 'mud-md-table-wrap';

/** 复制文本：优先 Clipboard API，内网 HTTP / 旧 WebView 回退到 execCommand。 */
async function copyText(text: string): Promise<void> {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  area.select();
  const copied = document.execCommand('copy');
  area.remove();
  if (!copied) {
    throw new Error('当前环境不支持复制，请手动长按选择文本');
  }
}

/** 给已渲染容器补代码块复制按钮与表格滚动容器。 */
export function decorateMarkdownDom(root: HTMLElement): void {
  if (!root) {
    return;
  }

  root.querySelectorAll('table').forEach((table) => {
    if (table.parentElement?.classList.contains(TABLE_WRAP_CLASS)) {
      return;
    }
    const wrapper = document.createElement('div');
    wrapper.className = TABLE_WRAP_CLASS;
    table.replaceWith(wrapper);
    wrapper.append(table);
  });

  root.querySelectorAll('pre').forEach((pre) => {
    if (pre.querySelector(`.${COPY_CLASS}`)) {
      return;
    }
    const code = pre.querySelector('code');
    if (!code) {
      return;
    }
    const button = document.createElement('button');
    button.type = 'button';
    button.className = COPY_CLASS;
    button.textContent = '复制';
    button.addEventListener('click', async () => {
      try {
        await copyText(code.textContent ?? '');
        button.textContent = '已复制';
      } catch {
        button.textContent = '复制失败';
      }
      window.setTimeout(() => {
        button.textContent = '复制';
      }, 1500);
    });
    pre.append(button);
  });
}
