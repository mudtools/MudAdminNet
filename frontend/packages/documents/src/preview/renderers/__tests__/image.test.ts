import { createApp, h, nextTick } from 'vue';

import { afterEach, describe, expect, it } from 'vitest';

import ImageRenderer from '../image.vue';

let unmountFns: (() => void)[] = [];

function mountImage(initial: { fileName?: string; src: string }) {
  const errors: string[] = [];
  const app = createApp({
    setup() {
      return () =>
        h(ImageRenderer, {
          fileName: initial.fileName,
          src: initial.src,
          onError: (message: string) => errors.push(message),
        });
    },
  });
  const container = document.createElement('div');
  document.body.appendChild(container);
  app.mount(container);
  const unmount = () => {
    app.unmount();
    container.remove();
  };
  unmountFns.push(unmount);
  return { container, errors, unmount };
}

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  unmountFns = [];
});

describe('DocumentImageRenderer', () => {
  it('按原图地址展示图片并保留文件名替代文本', async () => {
    const { container } = mountImage({
      fileName: '示例图片.png',
      src: 'blob:image-1',
    });
    await nextTick();

    const image = container.querySelector('img');
    expect(image).not.toBeNull();
    expect(image?.getAttribute('src')).toBe('blob:image-1');
    expect(image?.getAttribute('alt')).toBe('示例图片.png');
  });

  it('图片加载失败时触发 error 事件并展示降级提示', async () => {
    const { container, errors } = mountImage({
      fileName: 'broken.png',
      src: 'blob:broken',
    });
    await nextTick();

    container.querySelector('img')?.dispatchEvent(new Event('error'));
    await nextTick();

    expect(errors).toEqual(['图片渲染失败']);
    expect(container.querySelector('img')).toBeNull();
    expect(container.textContent).toContain('图片渲染失败，请下载后查看。');
  });
});
