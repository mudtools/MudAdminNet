import type { Ref } from 'vue';

const PRINT_STYLE = `
  @page { size: A4 portrait; margin: 12mm; }
  html, body { background: #fff !important; color: #000; }
  body { font-size: 12px; line-height: 1.6; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  img, svg { max-width: 100% !important; }
  button, .ant-btn, .ant-upload-select { display: none !important; }
  table { width: 100% !important; border-collapse: collapse; }
  table td, table th { border: 1px solid #d9d9d9 !important; padding: 6px 8px; }
  tr, .wf-print-row { break-inside: avoid; }
  .wf-print-section { break-inside: auto; }
  .wf-print-block { break-inside: avoid; }
  .ant-timeline { margin: 0; }
`;

/** 等待克隆文档中的图片、样式与字体就绪，避免打印内容空白或布局抖动 */
async function waitForPrintResources(frameDoc: Document, frameWindow: Window) {
  const pending: Promise<void>[] = [];
  for (const image of Array.from(frameDoc.images)) {
    image.loading = 'eager';
    if (!image.complete) {
      pending.push(
        new Promise<void>((resolve) => {
          image.addEventListener('load', () => resolve(), { once: true });
          image.addEventListener('error', () => resolve(), { once: true });
        }),
      );
    }
  }
  for (const link of Array.from(
    frameDoc.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"]'),
  )) {
    if (!link.sheet) {
      pending.push(
        new Promise<void>((resolve) => {
          link.addEventListener('load', () => resolve(), { once: true });
          link.addEventListener('error', () => resolve(), { once: true });
        }),
      );
    }
  }
  pending.push(
    frameDoc.fonts?.ready.then(() => undefined) ?? Promise.resolve(),
  );
  await Promise.race([
    Promise.all(pending),
    new Promise<void>((resolve) => frameWindow.setTimeout(resolve, 5000)),
  ]);
}

/** 打印：克隆详情 DOM 到 iframe，复制当前页面样式，保证 A4 下与屏幕一致且不横向溢出 */
export function useFormDataPrint(
  rootRef: Ref<HTMLElement | undefined>,
  detailTitle: () => string,
  onError: () => void,
) {
  async function handlePrint() {
    const root = rootRef.value;
    if (!root) {
      return;
    }
    const iframe = document.createElement('iframe');
    iframe.setAttribute('aria-hidden', 'true');
    iframe.style.cssText =
      'position:fixed;right:0;bottom:0;width:0;height:0;border:0;';
    document.body.appendChild(iframe);
    const frameDoc = iframe.contentDocument;
    const frameWindow = iframe.contentWindow;
    if (!frameDoc || !frameWindow) {
      iframe.remove();
      return;
    }

    frameDoc.open();
    frameDoc.write(
      '<!doctype html><html><head><meta charset="utf-8"></head><body></body></html>',
    );
    frameDoc.close();
    frameDoc.title = detailTitle();

    document
      .querySelectorAll('style, link[rel="stylesheet"], link[rel="preload"]')
      .forEach((node) => frameDoc.head.appendChild(node.cloneNode(true)));

    const style = frameDoc.createElement('style');
    style.textContent = PRINT_STYLE;
    frameDoc.head.appendChild(style);

    const content = frameDoc.createElement('div');
    content.className = 'wf-print-root';
    content.innerHTML = root.innerHTML;
    frameDoc.body.appendChild(content);

    const cleanup = () => {
      iframe.remove();
    };
    frameWindow.addEventListener('afterprint', cleanup, { once: true });
    try {
      await waitForPrintResources(frameDoc, frameWindow);
      frameWindow.focus();
      frameWindow.print();
      // 部分浏览器不派发 afterprint（或被拦截），兜底清理（打印对话框可能长时间停留）
      frameWindow.setTimeout(cleanup, 60_000);
    } catch {
      onError();
      cleanup();
    }
  }

  return { handlePrint };
}
