import type {
  MobileDeviceInfo,
  MobileSafeAreaInsets,
  UseMobileDeviceOptions,
} from '../types';

import { ref } from 'vue';

interface SafeArea {
  top?: number;
  right?: number;
  bottom?: number;
  left?: number;
}

interface StatusBarLike {
  getInfo?: () => Promise<{ insets?: SafeArea }>;
}

interface DeviceLike {
  getInfo?: () => Promise<{
    androidSDKVersion?: number;
    iOSVersion?: string;
    model?: string;
    operatingSystem?: string;
    platform?: string;
    webViewVersion?: string;
  }>;
}

interface CapacitorBridge {
  Capacitor?: {
    getPlatform?: () => string;
    isNativePlatform?: () => boolean;
    Plugins?: Record<string, unknown>;
  };
}

type MobileWindow = Window & {
  Capacitor?: CapacitorBridge['Capacitor'];
  visualViewport?: VisualViewport;
};

function getWindow(): MobileWindow | undefined {
  return typeof window === 'undefined' ? undefined : (window as MobileWindow);
}

function getBridge(): CapacitorBridge | undefined {
  const target = getWindow();
  return target?.Capacitor ? target : undefined;
}

function detectPlatform(): MobileDeviceInfo['platform'] {
  const bridgePlatform = getBridge()?.Capacitor?.getPlatform?.();
  if (bridgePlatform === 'ios' || bridgePlatform === 'android') {
    return bridgePlatform;
  }
  if (typeof navigator === 'undefined') return 'unknown';
  const source = `${navigator.userAgent} ${navigator.platform}`.toLowerCase();
  if (/iphone|ipad|ipod/.test(source)) return 'ios';
  if (/android/.test(source)) return 'android';
  return 'h5';
}

/** 不直接依赖 Capacitor 运行时，H5 可安全加载。 */
export function isNativePlatform() {
  const capacitor = getBridge()?.Capacitor;
  if (!capacitor) return false;
  return capacitor.isNativePlatform
    ? capacitor.isNativePlatform()
    : capacitor.getPlatform?.() !== 'web';
}

function toPixels(value: unknown, dimension: number) {
  const numeric = typeof value === 'string' ? Number.parseFloat(value) : value;
  if (typeof numeric !== 'number' || !Number.isFinite(numeric)) return 0;
  return Math.max(0, Math.min(numeric, dimension));
}

function readCssInsets(): MobileSafeAreaInsets {
  const target = getWindow();
  if (!target || typeof document === 'undefined') {
    return { top: 0, right: 0, bottom: 0, left: 0 };
  }
  const style = getComputedStyle(document.documentElement);
  const read = (variable: string, edge: string, dimension: number) =>
    toPixels(
      style.getPropertyValue(variable) ||
        style.getPropertyValue(`env(${edge})`),
      dimension,
    );
  return {
    top: read('--mud-safe-area-top', 'safe-area-inset-top', target.innerHeight),
    right: read(
      '--mud-safe-area-right',
      'safe-area-inset-right',
      target.innerWidth,
    ),
    bottom: read(
      '--mud-safe-area-bottom',
      'safe-area-inset-bottom',
      target.innerHeight,
    ),
    left: read(
      '--mud-safe-area-left',
      'safe-area-inset-left',
      target.innerWidth,
    ),
  };
}

function fallbackDeviceInfo(): MobileDeviceInfo {
  const target = getWindow();
  const width = target?.innerWidth ?? 0;
  const height = target?.innerHeight ?? 0;
  const platform = detectPlatform();
  const standalone =
    typeof navigator !== 'undefined' &&
    (navigator as Navigator & { standalone?: boolean }).standalone === true;
  return {
    platform,
    isNative: isNativePlatform(),
    isIos: platform === 'ios',
    isAndroid: platform === 'android',
    isStandalone: standalone,
    pixelRatio: target?.devicePixelRatio || 1,
    viewportWidth: width,
    viewportHeight: height,
    screenWidth: typeof screen === 'undefined' ? width : screen.width,
    screenHeight: typeof screen === 'undefined' ? height : screen.height,
    safeAreaInsets: readCssInsets(),
  };
}

function viewportDeviceInfo(): MobileDeviceInfo {
  const target = getWindow();
  return {
    ...fallbackDeviceInfo(),
    viewportWidth: target?.visualViewport?.width ?? target?.innerWidth ?? 0,
    viewportHeight: target?.visualViewport?.height ?? target?.innerHeight ?? 0,
  };
}

async function nativeInfo() {
  const device = getBridge()?.Capacitor?.Plugins?.Device as
    DeviceLike | undefined;
  const info = await device?.getInfo?.();
  if (!info) return undefined;
  const platform =
    info.platform === 'ios' || info.platform === 'android'
      ? info.platform
      : info.platform === 'web'
        ? 'web'
        : 'unknown';
  return { ...info, platform } as const;
}

async function nativeInsets(): Promise<MobileSafeAreaInsets | undefined> {
  const statusBar = getBridge()?.Capacitor?.Plugins?.StatusBar as
    StatusBarLike | undefined;
  const info = await statusBar?.getInfo?.();
  if (!info?.insets) return undefined;
  const target = getWindow();
  const ratio = target?.devicePixelRatio || 1;
  const cssPixels = (value: number | undefined, dimension: number) =>
    toPixels((value ?? 0) / ratio, dimension);
  return {
    top: cssPixels(info.insets.top, target?.innerHeight ?? 0),
    right: cssPixels(info.insets.right, target?.innerWidth ?? 0),
    bottom: cssPixels(info.insets.bottom, target?.innerHeight ?? 0),
    left: cssPixels(info.insets.left, target?.innerWidth ?? 0),
  };
}

/** 安全区与设备信息；桥接信息不可用时明确退回 Web 值。 */
export function useMobileDevice(options: UseMobileDeviceOptions = {}) {
  const { fallbackToWeb = true, watchViewport = true } = options;
  const device = ref<MobileDeviceInfo>(viewportDeviceInfo());
  const nativeDevice = ref<Awaited<ReturnType<typeof nativeInfo>>>();
  const source = ref<'fallback' | 'native' | 'web'>(
    isNativePlatform() ? 'native' : fallbackToWeb ? 'web' : 'fallback',
  );
  const ready = ref(false);

  async function refresh() {
    if (isNativePlatform()) {
      try {
        const [info, insets] = await Promise.all([
          nativeInfo(),
          nativeInsets(),
        ]);
        nativeDevice.value = info;
        device.value = {
          ...viewportDeviceInfo(),
          ...(info
            ? {
                platform: info.platform === 'web' ? 'h5' : info.platform,
                isIos: info.platform === 'ios',
                isAndroid: info.platform === 'android',
              }
            : {}),
          safeAreaInsets: insets ?? readCssInsets(),
        };
        source.value = 'native';
      } catch {
        device.value = viewportDeviceInfo();
        source.value = 'fallback';
      }
    } else {
      device.value = viewportDeviceInfo();
      source.value = fallbackToWeb ? 'web' : 'fallback';
    }
    ready.value = true;
  }

  const onViewportChange = () => {
    device.value = viewportDeviceInfo();
  };
  const target = getWindow();
  if (watchViewport && target) {
    target.addEventListener('resize', onViewportChange, { passive: true });
    target.visualViewport?.addEventListener('resize', onViewportChange, {
      passive: true,
    });
  }

  void refresh();
  return { device, nativeDevice, source, ready, refresh };
}

/** 获取 CSS 像素安全区，不依赖 Capacitor 类型包。 */
export async function getSafeAreaInsets() {
  if (isNativePlatform()) {
    const insets = await nativeInsets();
    if (insets) return insets;
  }
  return readCssInsets();
}

/** 读取 Capacitor Device 信息；未安装或非原生时返回 undefined。 */
export async function getNativeDeviceInfo() {
  return isNativePlatform() ? nativeInfo() : undefined;
}
