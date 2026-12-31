import { describe, expect, it } from 'vitest';

import {
  buildCropperTemplate,
  getCanvasSizeOptions,
  normalizeCssSize,
} from '../src/cropper-utils';

describe('cropper 工具函数', () => {
  it('normalizeCssSize 仅纯数字补 px，其余带单位值原样返回', () => {
    expect(normalizeCssSize(360)).toBe('360px');
    expect(normalizeCssSize('360')).toBe('360px');
    expect(normalizeCssSize('50%')).toBe('50%');
    expect(normalizeCssSize(' 12rem ')).toBe('12rem');
  });

  it('圆形裁剪模板去除选区矩形描边', () => {
    expect(buildCropperTemplate(true)).not.toContain('outlined');
    expect(buildCropperTemplate(false)).toContain('outlined');
  });

  it('按原图分辨率计算输出尺寸并受 maxSize 与短边约束', () => {
    const image = {
      $image: { naturalHeight: 400, naturalWidth: 400 },
      getBoundingClientRect: () => ({ height: 200, width: 200 }),
    };
    const selection = { height: 100, width: 100 };
    const instance = { getCropperImage: () => image } as any;

    expect(getCanvasSizeOptions(instance, selection as any, undefined)).toEqual(
      { height: 200, width: 200 },
    );
    expect(getCanvasSizeOptions(instance, selection as any, 128)).toEqual({
      height: 128,
      width: 128,
    });
    expect(
      getCanvasSizeOptions(
        {
          getCropperImage: () => ({
            ...image,
            $image: { naturalHeight: 50, naturalWidth: 50 },
          }),
        } as any,
        selection as any,
        undefined,
      ),
    ).toEqual({ height: 100, width: 100 });
  });

  it('缺少有效图片或选区尺寸时返回空配置', () => {
    expect(
      getCanvasSizeOptions(
        { getCropperImage: () => null } as any,
        {
          width: 100,
        } as any,
      ),
    ).toEqual({});
    expect(
      getCanvasSizeOptions(
        {
          getCropperImage: () => ({
            $image: { naturalHeight: 0, naturalWidth: 100 },
            getBoundingClientRect: () => ({ height: 1, width: 1 }),
          }),
        } as any,
        { width: 100 } as any,
      ),
    ).toEqual({});
  });
});
