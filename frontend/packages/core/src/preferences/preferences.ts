import type { DeepPartial } from '@mud/foundation';

import type { EffectScope } from 'vue';

import type { IStorageDriver } from '../cache/index.js';
import type {
  CustomPreferencesRecord,
  InitialOptions,
  Preferences,
  PreferencesExtension,
} from './types';

import { effectScope, markRaw, reactive, readonly, ref, watch } from 'vue';

import { merge } from '@mud/foundation';
import {
  breakpointsTailwind,
  useBreakpoints,
  useMediaQuery,
} from '@vueuse/core';

import { MemoryStorageDriver, StorageManager } from '../cache/index.js';
import { defaultPreferences } from './config';
import {
  resolveCustomPreferencesDefaults,
  sanitizeCustomPreferences,
} from './preference-schema';
import {
  applyColorMode,
  applyPlatformDataset,
  applyUiStyle,
} from './preferences-dom';
import { updateCSSVariables } from './update-css-variables';

const STORAGE_KEYS = {
  CUSTOM: 'preferences-custom',
  MAIN: 'preferences',
  LOCALE: 'preferences-locale',
  THEME: 'preferences-theme',
} as const;

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** 深拷贝普通对象/数组，切断与默认配置、调用方入参和缓存对象的引用共享 */
function cloneDeep<T>(value: T): T {
  if (Array.isArray(value)) {
    return value.map((item) => cloneDeep(item)) as T;
  }
  if (isPlainObject(value)) {
    return Object.fromEntries(
      Object.entries(value).map(([key, nested]) => [key, cloneDeep(nested)]),
    ) as T;
  }
  return value;
}

/**
 * 将源对象深度写入目标对象且保留下层对象引用：
 * 偏好状态里的 `app` 等嵌套对象被 usePreferences 持有，若整体替换引用会丢响应式。
 */
function assignDeep(target: object, source: object): void {
  const targetRecord = target as Record<string, unknown>;
  for (const [key, value] of Object.entries(source)) {
    const current = targetRecord[key];
    if (isPlainObject(value) && isPlainObject(current)) {
      assignDeep(current, value);
    } else if (isPlainObject(value)) {
      targetRecord[key] = cloneDeep(value);
    } else if (Array.isArray(value)) {
      targetRecord[key] = [...value];
    } else {
      targetRecord[key] = value;
    }
  }
}

class PreferenceManager {
  private cache: StorageManager;
  private customPreferencesExtension: null | PreferencesExtension<CustomPreferencesRecord> =
    null;
  private customState = reactive<CustomPreferencesRecord>({});
  private readonly driver?: IStorageDriver;
  private initialCustomPreferences: CustomPreferencesRecord = {};
  private initialPreferences: Preferences = cloneDeep(defaultPreferences);
  private initPromise: null | Promise<void> = null;
  private isInitialized = false;
  /** 初始化完成/重置时递增，供 usePreferences 的 computed 感知非响应式配置与初始值变化 */
  private revision = ref(0);
  private saveTimer: null | ReturnType<typeof setTimeout> = null;
  private scope: EffectScope | null = null;
  private state: Preferences;

  constructor(driver?: IStorageDriver) {
    this.driver = driver;
    this.cache = new StorageManager({
      driver: driver ?? new MemoryStorageDriver(),
    });
    // 构造函数不再同步读取缓存，使用默认值初始化
    // 真正的缓存加载在 initPreferences 中完成（已经是 async）
    // 深拷贝默认值：merge 单源时不复制嵌套对象，浅拷贝会让多个管理器共享 app/theme
    this.state = reactive<Preferences>(cloneDeep(defaultPreferences));
  }

  /**
   * 清除所有缓存的偏好设置
   */
  clearCache = async () => {
    await Promise.all(
      Object.values(STORAGE_KEYS).map((key) => this.cache.removeItem(key)),
    );
  };

  /** 释放监听与计时器：组件卸载 / 测试销毁管理器时调用，避免全局 watch 与 matchMedia 泄漏 */
  dispose = () => {
    this.scope?.stop();
    this.scope = null;
    if (this.saveTimer !== null) {
      clearTimeout(this.saveTimer);
      this.saveTimer = null;
    }
  };

  /**
   * 获取扩展偏好设置
   */
  getCustomPreferences = <
    TCustomPreferences extends object = CustomPreferencesRecord,
  >() => {
    return readonly(this.customState) as Readonly<TCustomPreferences>;
  };

  /**
   * 获取初始化扩展偏好设置
   */
  getInitialCustomPreferences = <
    TCustomPreferences extends object = CustomPreferencesRecord,
  >() => {
    void this.revision.value;
    return this.cloneValue(
      this.initialCustomPreferences,
    ) as Readonly<TCustomPreferences>;
  };

  /**
   * 获取初始化偏好设置
   */
  getInitialPreferences = () => {
    void this.revision.value;
    return this.initialPreferences;
  };

  /**
   * 获取当前偏好设置（只读）
   */
  getPreferences = () => {
    return readonly(this.state);
  };

  /**
   * 获取扩展偏好设置配置
   */
  getPreferencesExtension = <
    TCustomPreferences extends object = CustomPreferencesRecord,
  >() => {
    void this.revision.value;
    return this.customPreferencesExtension
      ? (this.cloneValue(this.customPreferencesExtension) as Readonly<
          PreferencesExtension<TCustomPreferences>
        >)
      : null;
  };

  /**
   * 初始化偏好设置
   * @param options - 初始化配置项
   * @param options.namespace - 命名空间，用于隔离不同应用的配置
   * @param options.overrides - 要覆盖的偏好设置
   */
  initPreferences = async <
    TCustomPreferences extends object = CustomPreferencesRecord,
  >({
    namespace,
    overrides,
    extension,
  }: InitialOptions<TCustomPreferences>) => {
    // 防止重复初始化与并发初始化
    if (this.isInitialized) {
      return;
    }
    if (this.initPromise) {
      await this.initPromise;
      return;
    }
    const task = this.initializePreferences({
      namespace,
      overrides,
      extension,
    });
    this.initPromise = task;
    try {
      await task;
    } finally {
      if (this.initPromise === task) {
        this.initPromise = null;
      }
    }
  };

  /**
   * 重置偏好设置到初始状态
   */
  resetPreferences = async () => {
    // 将状态重置为初始偏好设置（保留嵌套对象引用以维持响应式）
    assignDeep(this.state, this.initialPreferences);
    this.replaceCustomPreferences(this.initialCustomPreferences);

    // 保存偏好设置至缓存
    await this.saveToCache();

    // 直接触发 UI 更新
    this.handleUpdates(this.state);
  };

  /**
   * 更新扩展偏好设置
   * @param updates - 要更新的扩展偏好设置
   */
  updateCustomPreferences = (updates: DeepPartial<object>) => {
    if (!this.customPreferencesExtension) {
      return;
    }

    const sanitizedUpdates = sanitizeCustomPreferences(
      this.customPreferencesExtension,
      updates as DeepPartial<CustomPreferencesRecord>,
    );

    if (Object.keys(sanitizedUpdates).length === 0) {
      return;
    }

    this.replaceCustomPreferences(
      merge({}, sanitizedUpdates, markRaw(this.customState)),
    );
    this.scheduleSave();
  };

  /**
   * 更新偏好设置
   * @param updates - 要更新的偏好设置
   */
  updatePreferences = (updates: DeepPartial<Preferences>) => {
    // 深度合并更新内容和当前状态
    const mergedState = merge({}, updates, markRaw(this.state));
    assignDeep(this.state, mergedState);

    // 根据更新的值执行更新
    this.handleUpdates(updates);

    // 保存到缓存（fire-and-forget，通过 debounce 控制频率）
    this.scheduleSave();
  };

  private cloneValue<T>(value: T): T {
    return cloneDeep(value);
  }

  /**
   * 处理更新
   * @param updates - 更新的偏好设置
   */
  private handleUpdates(updates: DeepPartial<Preferences>) {
    const { theme, app } = updates;

    if (theme && Object.keys(theme).length > 0) {
      updateCSSVariables(this.state);
      applyUiStyle(this.state);
    }

    if (
      app &&
      (Reflect.has(app, 'colorGrayMode') || Reflect.has(app, 'colorWeakMode'))
    ) {
      applyColorMode(this.state);
    }
  }

  private async initializePreferences<
    TCustomPreferences extends object = CustomPreferencesRecord,
  >({ namespace, overrides, extension }: InitialOptions<TCustomPreferences>) {
    // 使用命名空间初始化存储管理器
    this.cache = new StorageManager({
      driver: this.driver,
      prefix: namespace,
    });

    // 合并初始偏好设置：前面的对象优先，后面的对象仅补齐缺失字段；深拷贝避免污染默认值与调用方入参
    this.initialPreferences = cloneDeep(
      merge({}, overrides, defaultPreferences),
    );
    this.customPreferencesExtension = (extension ??
      null) as null | PreferencesExtension<CustomPreferencesRecord>;
    this.initialCustomPreferences = resolveCustomPreferencesDefaults(
      this.customPreferencesExtension,
    );

    // 加载缓存的偏好设置；品牌标识由构建配置统一决定，避免历史缓存沿用旧名称或空 Logo。
    // defaultAvatar 同样是构建期静态资源地址（dev 为 /@fs 路径、生产为带哈希的文件名），
    // 一旦仓库迁移或重新构建，历史缓存里的旧地址必然 404，表现为全站头像裂图；必须与品牌标识一样强制覆盖。
    const cachedPreferences = (await this.loadFromCache()) || {};
    const mergedPreference = merge(
      {},
      {
        app: {
          defaultAvatar: this.initialPreferences.app.defaultAvatar,
          name: this.initialPreferences.app.name,
          subtitle: this.initialPreferences.app.subtitle ?? '',
        },
        logo: {
          source: this.initialPreferences.logo.source,
          sourceDark:
            this.initialPreferences.logo.sourceDark ??
            this.initialPreferences.logo.source,
        },
      },
      cachedPreferences,
      this.initialPreferences,
    );

    // 更新偏好设置
    this.updatePreferences(mergedPreference);

    const cachedCustom = (await this.loadCustomFromCache()) || {};
    this.replaceCustomPreferences(
      merge(
        {},
        sanitizeCustomPreferences(
          this.customPreferencesExtension,
          cachedCustom,
        ),
        this.initialCustomPreferences,
      ),
    );
    await this.saveToCache();

    // 设置监听器
    this.setupWatcher();

    // 初始化平台标识
    applyPlatformDataset();

    this.isInitialized = true;
    this.revision.value += 1;
  }

  /**
   * 从缓存加载扩展偏好设置
   * @returns 缓存的扩展偏好设置，如果不存在则返回 null
   */
  private async loadCustomFromCache(): Promise<CustomPreferencesRecord | null> {
    return this.cache.getItem<CustomPreferencesRecord>(STORAGE_KEYS.CUSTOM);
  }

  /**
   * 从缓存加载偏好设置
   * @returns 缓存的偏好设置，如果不存在则返回 null
   */
  private async loadFromCache(): Promise<null | Preferences> {
    return this.cache.getItem<Preferences>(STORAGE_KEYS.MAIN);
  }

  private replaceCustomPreferences(preferences: CustomPreferencesRecord) {
    Object.keys(this.customState).forEach((key) => {
      Reflect.deleteProperty(this.customState, key);
    });
    Object.assign(this.customState, preferences);
  }

  /**
   * 保存偏好设置到缓存
   */
  private async saveToCache() {
    try {
      await this.cache.setItem(STORAGE_KEYS.MAIN, this.cloneValue(this.state));
      await this.cache.setItem(STORAGE_KEYS.LOCALE, this.state.app.locale);
      await this.cache.setItem(STORAGE_KEYS.THEME, this.state.theme.mode);

      if (this.customPreferencesExtension) {
        await this.cache.setItem(STORAGE_KEYS.CUSTOM, {
          ...this.customState,
        });
        return;
      }

      await this.cache.removeItem(STORAGE_KEYS.CUSTOM);
    } catch (error) {
      console.error('Failed to save preferences to cache:', error);
    }
  }

  private scheduleSave() {
    if (this.saveTimer !== null) {
      clearTimeout(this.saveTimer);
    }
    this.saveTimer = setTimeout(() => {
      this.saveTimer = null;
      void this.saveToCache();
    }, 150);
  }

  /**
   * 监听状态和系统偏好设置的变化
   */
  private setupWatcher() {
    if (this.isInitialized || typeof window === 'undefined') {
      return;
    }

    // 用 effectScope 托管全局 watch / 媒体查询监听，dispose 时统一停止
    this.scope = effectScope();
    this.scope.run(() => {
      // 监听断点，判断是否移动端
      const breakpoints = useBreakpoints(breakpointsTailwind);
      const isMobile = breakpoints.smaller('md');

      watch(
        () => isMobile.value,
        (val) => {
          this.updatePreferences({
            app: { isMobile: val },
          });
        },
        { immediate: true },
      );

      // 监听系统主题偏好设置变化（仅在自动模式下跟随系统主题）
      const isSystemDark = useMediaQuery('(prefers-color-scheme: dark)');
      watch(isSystemDark, (isDark) => {
        if (this.state.theme.mode === 'auto') {
          // 先应用实际的主题
          this.updatePreferences({
            theme: { mode: isDark ? 'dark' : 'light' },
          });
          // 再恢复为 auto 模式，保持跟随系统的状态
          this.updatePreferences({
            theme: { mode: 'auto' },
          });
        }
      });
    });
  }
}

export { PreferenceManager };
