import { mount } from '@vue/test-utils';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import CropperImage from '../src/cropper.vue';

const harness = vi.hoisted(() => ({
  instances: [] as any[],
  readyResolvers: [] as Array<(value: unknown) => void>,
}));

vi.mock('cropperjs', () => {
  class CropperMock {
    canvas: any;
    destroy = vi.fn();
    image: any;
    options: any;
    selection: any;
    src: string;

    constructor(img: HTMLImageElement, options: any) {
      this.options = options;
      // 构造时 Cropper 会同步读取 img.src，用于验证图源切换的时序
      this.src = img.getAttribute('src') ?? '';
      this.image = {
        $center: vi.fn(),
        $image: { naturalHeight: 400, naturalWidth: 400 },
        addEventListener: vi.fn(),
        getBoundingClientRect: () => ({ height: 200, width: 200 }),
        removeEventListener: vi.fn(),
        $ready: vi.fn(
          () =>
            new Promise((resolve) => {
              (this as any)._resolveReady = resolve;
            }),
        ),
      };
      this.selection = {
        $reset: vi.fn(),
        $toCanvas: vi.fn(async () => ({
          height: 100,
          toBlob: (cb: (blob: Blob) => void) =>
            cb(new Blob(['x'], { type: 'image/png' })),
          width: 100,
        })),
        addEventListener: vi.fn(),
        height: 100,
        removeEventListener: vi.fn(),
        width: 100,
        x: 0,
        y: 0,
      };
      this.canvas = {
        getBoundingClientRect: () => ({
          height: 100,
          width: 100,
          x: 0,
          y: 0,
        }),
      };
      harness.instances.push(this);
    }

    getCropperCanvas() {
      return this.canvas;
    }

    getCropperImage() {
      return this.image;
    }

    getCropperSelection() {
      return this.selection;
    }
  }
  return { default: CropperMock };
});

const originalRaf = globalThis.requestAnimationFrame;
const originalCancelRaf = globalThis.cancelAnimationFrame;

describe('CropperImage', () => {
  beforeEach(() => {
    harness.instances = [];
    harness.readyResolvers = [];
    vi.useFakeTimers();
    vi.stubGlobal('requestAnimationFrame', (cb: FrameRequestCallback) =>
      setTimeout(() => cb(0), 0),
    );
    vi.stubGlobal('cancelAnimationFrame', (id: any) => clearTimeout(id));
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.stubGlobal('requestAnimationFrame', originalRaf);
    vi.stubGlobal('cancelAnimationFrame', originalCancelRaf);
    vi.restoreAllMocks();
  });

  it('按圆形配置生成模板并归一化高度样式', () => {
    const wrapper = mount(CropperImage, {
      props: { circled: true, height: 360, src: 'https://example.com/a.png' },
    });
    expect(harness.instances).toHaveLength(1);
    expect(harness.instances[0].options.template).not.toContain('outlined');
    expect(wrapper.attributes('style')).toContain('height: 360px');
  });

  it('图片就绪且尺寸稳定后输出 ready 事件并居中复位选区', async () => {
    const wrapper = mount(CropperImage, {
      props: { src: 'https://example.com/a.png' },
    });
    const instance = harness.instances[0];
    (instance as any)._resolveReady();
    await vi.waitFor(() => {
      expect(wrapper.emitted('ready')).toBeTruthy();
    });
    expect(instance.image.$center).toHaveBeenCalledWith('contain');
    expect(instance.selection.$reset).toHaveBeenCalled();
  });

  it('切换图片源时销毁旧实例并移除旧监听，再重建', async () => {
    const wrapper = mount(CropperImage, {
      props: { src: 'https://example.com/a.png' },
    });
    const first = harness.instances[0];
    await wrapper.setProps({ src: 'https://example.com/b.png' });

    expect(harness.instances).toHaveLength(2);
    expect(harness.instances[0].src).toBe('https://example.com/a.png');
    expect(harness.instances[1].src).toBe('https://example.com/b.png');
    expect(first.destroy).toHaveBeenCalledTimes(1);
    expect(first.image.removeEventListener).toHaveBeenCalledWith(
      'transform',
      expect.any(Function),
    );
    expect(first.selection.removeEventListener).toHaveBeenCalledWith(
      'change',
      expect.any(Function),
    );

    // 旧图片就绪不得再触发 ready
    (first as any)._resolveReady();
    await vi.runAllTimersAsync();
    expect(wrapper.emitted('ready')).toBeUndefined();
  });

  it('卸载时销毁实例并作废尚未就绪的响应', async () => {
    const wrapper = mount(CropperImage, {
      props: { src: 'https://example.com/a.png' },
    });
    const instance = harness.instances[0];
    wrapper.unmount();
    expect(instance.destroy).toHaveBeenCalledTimes(1);
    (instance as any)._resolveReady();
    await vi.runAllTimersAsync();
    expect(wrapper.emitted('ready')).toBeUndefined();
  });

  it('裁剪输出失败时上报 cropendError 并返回空字符串', async () => {
    const wrapper = mount(CropperImage, {
      props: { src: 'https://example.com/a.png' },
    });
    const instance = harness.instances[0];
    instance.selection.$toCanvas.mockRejectedValueOnce(new Error('canvas'));
    const data = await wrapper.vm.getCroppedDataURL();
    expect(data).toBe('');
    expect(wrapper.emitted('cropendError')).toHaveLength(1);
  });
});
