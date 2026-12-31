<script lang="ts" setup>
import type { CSSProperties } from 'vue';

import type { CropendResult, CropperProps } from './typing';

import {
  computed,
  onMounted,
  onUnmounted,
  ref,
  unref,
  useAttrs,
  watch,
} from 'vue';

import { useDebounceFn } from '@vueuse/core';
import Cropper from 'cropperjs';

import {
  buildCropperTemplate,
  normalizeCssSize,
  renderCroppedDataUrl,
} from './cropper-utils';

defineOptions({ name: 'CropperImage' });

const props = withDefaults(defineProps<CropperProps>(), {
  alt: '',
  circled: false,
  crossorigin: undefined,
  height: '360px',
  imageStyle: () => ({}),
  options: () => ({}),
  realTimePreview: true,
});

const emit = defineEmits<{
  /** 选区移动/缩放或图片变换后触发,返回裁剪结果(base64 + 选区信息) */
  cropend: [result: CropendResult];
  /** 裁剪过程出错(如 $toCanvas 抛错) */
  cropendError: [];
  /** 图片加载就绪、选区居中复位完成,返回 cropperjs 实例 */
  ready: [instance: Cropper];
  /** 原图加载失败(跨域被 CORS 拦截、404 等) */
  readyError: [];
}>();

const attrs = useAttrs();

type ElRef<T extends HTMLElement = HTMLDivElement> = null | T;
const imgElRef = ref<ElRef<HTMLImageElement>>();
const cropper = ref<Cropper | null>();

const prefixCls = 'cropper-image';
const debounceRealTimeCroppered = useDebounceFn(realTimeCroppered, 80);

const getClass = computed(() => [
  prefixCls,
  attrs.class,
  {
    [`${prefixCls}--circled`]: props.circled,
  },
]);

// v2 会把原图 display:none 并在其后插入 cropper-canvas,因此 wrapper 的高度/样式
// 即裁剪区样式。原图仅作为 src 来源,始终隐藏。
const getWrapperStyle = computed((): CSSProperties => ({
  height: normalizeCssSize(props.height),
  ...props.imageStyle,
}));

let destroyed = false;
/** 每次销毁/重建递增：旧实例迟到的 ready 结果不得作用到新实例 */
let initToken = 0;
let rafId: null | number = null;
const cleanupListeners: (() => void)[] = [];

function destroyCropper() {
  destroyed = true;
  initToken += 1;
  if (rafId !== null) {
    cancelAnimationFrame(rafId);
    rafId = null;
  }
  cleanupListeners.forEach((remove) => remove());
  cleanupListeners.length = 0;
  cropper.value?.destroy();
  cropper.value = null;
}

onMounted(init);

onUnmounted(destroyCropper);

watch(
  () => props.src,
  () => {
    destroyCropper();
    destroyed = false;
    init();
  },
);

function init() {
  const imgEl = unref(imgElRef);
  if (!imgEl) {
    return;
  }
  destroyed = false;
  const token = ++initToken;
  cropper.value = new Cropper(imgEl, {
    template: buildCropperTemplate(props.circled),
    ...props.options,
  });
  const image = cropper.value.getCropperImage();
  const selection = cropper.value.getCropperSelection();
  // 选区移动/缩放 或 图片变换(旋转/缩放/翻转)时,实时刷新预览
  if (image) {
    const onTransform = () => debounceRealTimeCroppered();
    image.addEventListener('transform', onTransform);
    cleanupListeners.push(() =>
      image.removeEventListener('transform', onTransform),
    );
  }
  if (selection) {
    const onChange = () => debounceRealTimeCroppered();
    selection.addEventListener('change', onChange);
    cleanupListeners.push(() =>
      selection.removeEventListener('change', onChange),
    );
  }
  // 不给 $ready 传 callback:cropperjs v2 内部对 callback 分支的 promise 未挂
  // .catch(见 dist 中 `promise.then(callback)`),图片加载失败(跨域被 CORS
  // 拦截、404 等)会抛 Uncaught (in promise) Failed to load the image source。
  // 这里改用它返回的 promise 自行接管成败:既驱动居中,又能静默走 readyError。
  image
    ?.$ready()
    .then(() => {
      if (destroyed || token !== initToken) {
        return;
      }
      // v2 的初始自动居中($center)依赖 getBoundingClientRect 读取 canvas 的实时
      // 像素尺寸。若此刻容器正处于弹窗进场动画(transform: scale)中,读到的是被
      // 缩放的中间态,算出的居中平移量每次都不同 → 图片落点随机。这里等容器尺寸
      // 连续两帧稳定(动画结束)后再主动重新居中并复位选区,消除竞态。
      centerWhenStable(() => {
        const active = cropper.value;
        if (destroyed || token !== initToken || !active) {
          return;
        }
        realTimeCroppered();
        emit('ready', active);
      });
    })
    .catch(() => {
      if (destroyed || token !== initToken) {
        return;
      }
      // 图片加载失败,交给上层给出可见反馈(关 loading + 提示)。
      emit('readyError');
    });
}

// 等 canvas 尺寸稳定后重新居中图片、复位选区,规避进场动画期间的居中竞态
function centerWhenStable(done: () => void) {
  let prevKey = '';
  let stableCount = 0;
  const tick = () => {
    rafId = null;
    if (destroyed) {
      return;
    }
    const instance = cropper.value;
    const image = instance?.getCropperImage();
    const canvas = instance?.getCropperCanvas();
    if (!instance || !image || !canvas) {
      return;
    }
    const rect = canvas.getBoundingClientRect();
    const key = `${rect.width}x${rect.height}x${rect.x}x${rect.y}`;
    if (key === prevKey) {
      stableCount += 1;
    } else {
      stableCount = 0;
      prevKey = key;
    }
    // 连续两帧尺寸/位置不变即认为动画结束、布局稳定
    if (stableCount >= 2) {
      image.$center('contain');
      instance.getCropperSelection()?.$reset();
      done();
      return;
    }
    rafId = requestAnimationFrame(tick);
  };
  rafId = requestAnimationFrame(tick);
}

// 实时预览输出上限:右侧预览容器 220px,256px 足够清晰且 png 编码快,避免每帧
// 生成原图分辨率大 canvas 阻塞主线程导致拖动卡顿。上传时另取原图分辨率版本。
const PREVIEW_MAX_SIZE = 256;

// Real-time display preview
async function realTimeCroppered() {
  if (!props.realTimePreview) {
    return;
  }
  const instance = cropper.value;
  const selection = instance?.getCropperSelection();
  const imgBase64 = await croppered(PREVIEW_MAX_SIZE);
  if (!imgBase64 || !selection) {
    return;
  }
  emit('cropend', {
    imgBase64,
    imgInfo: {
      height: selection.height,
      width: selection.width,
      x: selection.x,
      y: selection.y,
    },
  });
}

// event: return base64 and width and height information after cropping
async function croppered(maxSize?: number): Promise<string> {
  const instance = cropper.value;
  const selection = instance?.getCropperSelection();
  if (!instance || !selection) {
    return '';
  }
  const { dataUrl, failed } = await renderCroppedDataUrl(instance, selection, {
    circled: props.circled,
    maxSize,
  });
  if (failed) {
    emit('cropendError');
  }
  return dataUrl;
}

// 上传时调用:取原图分辨率(不限 maxSize)的裁剪结果,保证存高清
defineExpose({
  getCroppedDataURL: () => croppered(),
});
</script>
<template>
  <div :class="getClass" :style="getWrapperStyle">
    <img
      ref="imgElRef"
      :alt="alt"
      :crossorigin="crossorigin"
      :src="src"
      style="display: none"
    />
  </div>
</template>
<style lang="scss">
.cropper-image {
  cropper-canvas {
    width: 100%;
    height: 100%;
  }

  // cropperjs 的 selection outline 默认色不走 theme-color 属性(实测会回落到一个偏蓝的
  // 系统/默认值,接近主题色),会与白色 grid 不协调。这里显式钉成白色半透明,与 grid 一致。
  cropper-selection[outlined] {
    outline-color: rgb(255 255 255 / 50%) !important;
  }

  &--circled {
    cropper-selection,
    cropper-grid {
      border-radius: 50%;
    }

    // v2暂时没有circle 只能通过css实现
    // @see https://github.com/fengyuanchen/cropperjs/issues/1238#issuecomment-2943122939
    cropper-shade {
      border-radius: 50%;
    }

    // grid 内部的 # 分割线是直线,撑满 bounding box 后端点落在正方形边上、圆之外,
    // 会呈现"外方"观感。border-radius 不裁子元素,这里用 overflow:hidden 裁掉,
    // 使其只剩圆边框。handle 不在 grid 内(挂在 selection 上),不受影响。
    cropper-grid {
      overflow: hidden;
    }
  }
}
</style>
