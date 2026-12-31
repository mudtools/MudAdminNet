import type {
  AlovaInstanceType,
  HttpResponse,
  RequestConfig,
  RuntimeMessage,
} from '@mud/contracts/http';
import type {
  AxiosError,
  AxiosInstance,
  AxiosRequestConfig,
  AxiosResponse,
} from 'axios';

import type { PlatformErrorAction } from './error-codes.js';
import type { RuntimeSession } from './session.js';
import type { TokenRefreshOutcome } from './token-refresh.js';

import { axiosRequestAdapter } from '@alova/adapter-axios';
import {
  BusinessException,
  ContentTypeEnum,
  serializeQueryParams,
  UnauthorizedException,
} from '@mud/contracts/http';
import {
  AesEncryption,
  BaseAsymmetricEncryption,
  BaseSymmetricEncryption,
  BUSINESS_SUCCESS_CODE,
  DEFAULT_REQUEST_TIMEOUT,
  encodeBase64,
  randomStr,
  RsaEncryption,
  UNAUTHORIZED_CODE,
} from '@mud/foundation';
import { createAlova } from 'alova';
import VueHook from 'alova/vue';
import axios from 'axios';

import { resolvePlatformError } from './error-codes.js';
import { SESSION_TOKEN_ROTATED_ERROR_CODE } from './errors.js';

export interface RuntimeHttpOptions {
  apiBaseUrl: string;
  axiosInstance?: AxiosInstance;
  clientId: string;
  clientVersion: string;
  encryption?: {
    enabled: boolean;
    publicKey: string;
  };
  /**
   * 令牌续期入口（见 `createTokenRefresher`）。
   * 携带 `withToken` 的请求在发出前会先经过它，避免 request 撞上刚过期的 access_token。
   */
  ensureFreshToken?: (options?: {
    force?: boolean;
  }) => Promise<TokenRefreshOutcome>;
  getLocale: () => string;
  onUnauthorizedFailure?: (error: unknown) => void;
  /**
   * 平台级错误码（维护 / 会话撤销 / 版本过低 / 域不匹配 / 入口无权限）的处理入口。
   * 返回 true 表示端侧已给出反馈，运行时不再弹默认错误提示。
   */
  onPlatformError?: (action: PlatformErrorAction) => boolean;
  requestTimeout?: number;
  session: RuntimeSession;
  showMessage: (message: RuntimeMessage) => void;
  translate: (key: string) => string;
}

export interface RuntimeHttp {
  handleUnauthorized: () => never;
  http: AlovaInstanceType;
  setPlatformErrorHandler?: (
    handler: ((action: PlatformErrorAction) => boolean) | null,
  ) => void;
  setUnauthorizedHandler: (
    handler: (() => Promise<void> | void) | null,
  ) => void;
}

const defaultRequestConfig: AxiosRequestConfig & RequestConfig = {
  errorMessageMode: 'message',
  isReturnNativeResponse: false,
  isTransformResponse: true,
  successMessageMode: 'none',
  withToken: true,
};

interface RetryableRequestConfig extends RequestConfig {
  /** 本次请求是否已因令牌轮换重放过，防止 401 循环 */
  authRetried?: boolean;
}

function isBusinessPayload(value: unknown): value is HttpResponse {
  return (
    typeof value === 'object' &&
    value !== null &&
    typeof (value as { code?: unknown }).code === 'number'
  );
}

function parseBusinessPayload(raw: string): HttpResponse | undefined {
  try {
    const value: unknown = JSON.parse(raw);
    return isBusinessPayload(value) ? value : undefined;
  } catch {
    return undefined;
  }
}

async function readBusinessPayload(
  data: unknown,
): Promise<HttpResponse | undefined> {
  if (data instanceof Blob) {
    return parseBusinessPayload(await data.text());
  }
  if (typeof data === 'string') {
    return parseBusinessPayload(data);
  }
  return isBusinessPayload(data) ? data : undefined;
}

export function createRuntimeHttp(options: RuntimeHttpOptions): RuntimeHttp {
  const {
    apiBaseUrl,
    axiosInstance,
    clientId,
    clientVersion,
    encryption,
    ensureFreshToken,
    getLocale,
    onUnauthorizedFailure,
    onPlatformError,
    requestTimeout = DEFAULT_REQUEST_TIMEOUT,
    session,
    showMessage,
    translate,
  } = options;

  let unauthorizedHandler: (() => Promise<void> | void) | null = null;
  let unauthorizedProcessing = false;
  let platformErrorHandler: ((action: PlatformErrorAction) => boolean) | null =
    onPlatformError ?? null;

  const notify = (
    config: RequestConfig,
    message: string,
    type: 'error' | 'success',
  ) => {
    const mode =
      type === 'error' ? config.errorMessageMode : config.successMessageMode;
    if (mode === 'message' || mode === 'modal' || mode === 'notification') {
      showMessage({ message, mode, type });
    }
  };

  const handleUnauthorized = (): never => {
    const message = translate('ui.fallback.http.unauthorized');
    if (unauthorizedProcessing || !unauthorizedHandler) {
      throw new UnauthorizedException(message);
    }

    unauthorizedProcessing = true;
    void Promise.resolve()
      .then(() => unauthorizedHandler?.())
      .catch((error) => {
        onUnauthorizedFailure?.(error);
      })
      .finally(() => {
        showMessage({ message, type: 'error' });
        unauthorizedProcessing = false;
      });

    throw new UnauthorizedException(message);
  };

  /**
   * 401 的统一处置：先确认会话是否**真的**失效，再决定是否登出或重放请求。
   *
   * access_token 由 `active_timeout` 决定（管理端默认 30 分钟）且服务端不做滑动续期，
   * 所以 401 的首要成因是「令牌到期」而不是「会话被撤销」：
   * - 续期成功 → 自动重放原请求一次，用户无感恢复；
   * - 续期遇到网络或服务端故障 → 保留会话，否则一次网络抖动就会把用户踢下线；
   * - 续期被服务端明确拒绝、本端没有 refresh_token，或重放后仍 401 → 才真正登出。
   */
  const handleUnauthorizedResponse = async (
    config: RetryableRequestConfig,
    message: string,
    replay?: () => Promise<unknown>,
  ): Promise<unknown> => {
    if (config.skipUnauthorizedHandler) {
      throw new UnauthorizedException(message);
    }
    if (config.authRetried) {
      return handleUnauthorized();
    }
    let outcome: TokenRefreshOutcome;
    if (ensureFreshToken) {
      try {
        outcome = await ensureFreshToken({ force: true });
      } catch {
        // 续期入口自身异常按传输失败处理：保留会话，避免误登出
        outcome = 'network';
      }
    } else {
      outcome = 'skipped';
    }

    if (outcome === 'ok') {
      if (!replay) {
        throw new BusinessException(
          UNAUTHORIZED_CODE,
          message,
          SESSION_TOKEN_ROTATED_ERROR_CODE,
        );
      }
      config.authRetried = true;
      return await replay();
    }
    if (outcome === 'network') {
      const text = translate('ui.fallback.http.networkError');
      notify(config, text, 'error');
      throw new BusinessException(503, text);
    }
    return handleUnauthorized();
  };

  const fallbackStatusMessage = (status: number | undefined) => {
    const messages: Record<number, string> = {
      400: 'ui.fallback.http.badRequest',
      403: 'ui.fallback.http.forbidden',
      404: 'ui.fallback.http.notFound',
      408: 'ui.fallback.http.requestTimeout',
    };
    return translate(
      messages[status ?? 0] ?? 'ui.fallback.http.internalServerError',
    );
  };

  const throwBusinessError = async (
    payload: HttpResponse | undefined,
    config: RetryableRequestConfig,
    fallbackCode: number,
    fallbackMessage: string,
    replay?: () => Promise<unknown>,
  ): Promise<unknown> => {
    const code = payload?.code ?? fallbackCode;
    const message = payload?.msg || fallbackMessage;
    if (code === UNAUTHORIZED_CODE) {
      return await handleUnauthorizedResponse(config, message, replay);
    }
    // 平台级错误码交给端侧处理（维护态 / 升级 / 清会话 / 403 / 停留）；
    // 处理过的错误不再弹默认提示，避免「已经跳登录页还弹一次请求失败」。
    const platformAction = resolvePlatformError(payload?.errorCode);
    const handled = platformAction
      ? (platformErrorHandler?.(platformAction) ?? false)
      : false;
    if (!handled) {
      notify(config, message, 'error');
    }
    throw new BusinessException(code, message, payload?.errorCode);
  };

  const rejectErrorResponse = async (
    response: AxiosResponse,
    config: RetryableRequestConfig,
    replay?: () => Promise<unknown>,
  ): Promise<unknown> => {
    const payload = await readBusinessPayload(response.data);
    if (response.status === UNAUTHORIZED_CODE) {
      return await handleUnauthorizedResponse(
        config,
        payload?.msg || translate('ui.fallback.http.unauthorized'),
        replay,
      );
    }
    return await throwBusinessError(
      payload,
      config,
      response.status,
      fallbackStatusMessage(response.status),
      replay,
    );
  };

  const asymmetricEncryption: BaseAsymmetricEncryption | undefined =
    encryption?.enabled && encryption.publicKey
      ? new RsaEncryption({ publicKey: encryption.publicKey })
      : undefined;
  const symmetricEncryption: BaseSymmetricEncryption = new AesEncryption();

  const instance = createAlova({
    baseURL: apiBaseUrl,
    beforeRequest: async (request) => {
      const config = request.config as RetryableRequestConfig;
      // 缺省配置只补齐未声明项，显式传入的 false/none 不得被默认值覆盖
      config.errorMessageMode ??= defaultRequestConfig.errorMessageMode;
      config.isReturnNativeResponse ??=
        defaultRequestConfig.isReturnNativeResponse;
      config.isTransformResponse ??= defaultRequestConfig.isTransformResponse;
      config.successMessageMode ??= defaultRequestConfig.successMessageMode;
      config.withToken ??= defaultRequestConfig.withToken;
      config.headers ??= {};

      // 带令牌的请求先保证令牌新鲜：续期失败不阻断请求，
      // 真正的失效判定统一收敛到 401 分支（避免「网络抖动」被误判成「会话失效」）。
      // 登录 / 登出 / 验证码这类自证身份的请求（skipUnauthorizedHandler）不参与续期：
      // 登出前先轮换一次令牌既多一次往返，也会让服务端多留一条待撤销会话。
      if (
        config.withToken !== false &&
        !config.skipUnauthorizedHandler &&
        ensureFreshToken
      ) {
        try {
          await ensureFreshToken();
        } catch {
          // 续期本身异常不应让业务请求凭空失败
        }
      }

      if (config.withToken && session.accessToken) {
        config.headers.Authorization = `Bearer ${session.accessToken}`;
      }
      // 统一 BCP-47（zh-CN / en-US）；Content-Language 保留用于兼容 Java 源端读取习惯
      const locale = getLocale();
      config.headers['Accept-Language'] = locale;
      config.headers['Content-Language'] = locale;
      config.headers.ClientID = clientId;
      config.headers['X-Client-Version'] = clientVersion;
      if (config.idempotencyKey) {
        config.headers['Idempotency-Key'] = config.idempotencyKey;
      }
      if (config.expectedVersion !== undefined) {
        config.headers['X-Expected-Version'] = String(config.expectedVersion);
      }

      if (
        ['DELETE', 'GET'].includes(request.type?.toUpperCase() ?? '') &&
        config.params &&
        !config.paramsSerializer
      ) {
        config.paramsSerializer = serializeQueryParams;
      }

      if (
        asymmetricEncryption &&
        encryption?.enabled &&
        config.encrypt &&
        // 401 重放沿用首轮已加密的请求体与 encrypt-key，不能二次加密
        !config.authRetried &&
        ['POST', 'PUT'].includes(request.type?.toUpperCase() ?? '')
      ) {
        const key = randomStr(32);
        config.headers['encrypt-key'] = asymmetricEncryption.encrypt(
          encodeBase64(key),
        );
        config.transformRequest = (data) => data;
        request.data = symmetricEncryption.encrypt(
          typeof request.data === 'string'
            ? request.data
            : JSON.stringify(request.data ?? ''),
          key,
        );
        config.headers['Content-Type'] = ContentTypeEnum.JSON;
      }
    },
    cacheFor: null,
    requestAdapter: axiosRequestAdapter(
      axiosInstance ? { axios: axiosInstance } : undefined,
    ),
    responded: {
      onError: async (error, method) => {
        if (axios.isCancel(error)) {
          return Promise.reject(error);
        }
        const axiosError = error as AxiosError;
        const config = method.config as RetryableRequestConfig;
        let networkMessage = '';
        if (
          axiosError.code === 'ECONNABORTED' &&
          axiosError.message.includes('timeout')
        ) {
          networkMessage = translate('ui.fallback.http.requestTimeout');
        }
        if (axiosError.toString().includes('Network Error')) {
          networkMessage = translate('ui.fallback.http.networkError');
        }
        if (!axiosError.response) {
          notify(
            config,
            networkMessage || translate('http.apiRequestFailed'),
            'error',
          );
          return Promise.reject(error);
        }
        // Alova 用 onError 的返回值作为最终响应；类型声明是 void，这里透传重放结果
        return (await rejectErrorResponse(axiosError.response, config, () =>
          method.send(true),
        )) as void;
      },
      onSuccess: async (response, method) => {
        const config = method.config as RetryableRequestConfig;
        const replay = () => method.send(true);
        const isJsonResponse = (
          response.headers['content-type'] as string | undefined
        )?.includes('application/json');

        if (config.isReturnNativeResponse) {
          if (config.responseType === 'blob' && isJsonResponse) {
            const blob = response.data as unknown as Blob;
            const raw = await blob.text();
            const payload = parseBusinessPayload(raw);
            if (payload && payload.code !== BUSINESS_SUCCESS_CODE) {
              return await throwBusinessError(
                payload,
                config,
                response.status,
                translate('http.apiRequestFailed'),
                replay,
              );
            }
            // 错误检测已读取流，成功时还原 Blob，避免原生响应调用方拿到空流。
            response.data = new Blob([raw], { type: blob.type });
          }
          return response as AxiosResponse;
        }

        if (!config.isTransformResponse) {
          let data: unknown = response.data;
          if (isJsonResponse) {
            if (data instanceof Blob) {
              data = parseBusinessPayload(await data.text()) ?? data;
            } else if (typeof data === 'string') {
              data = parseBusinessPayload(data) ?? data;
            }
          }
          if (isBusinessPayload(data)) {
            if (data.code !== BUSINESS_SUCCESS_CODE) {
              return await throwBusinessError(
                data,
                config,
                response.status,
                translate('http.apiRequestFailed'),
                replay,
              );
            }
            return data;
          }
          return data;
        }

        const payload = response.data as HttpResponse | null | undefined;
        if (!isBusinessPayload(payload)) {
          throw new Error(translate('http.apiRequestFailed'));
        }
        if (payload.code === BUSINESS_SUCCESS_CODE) {
          const message = payload.msg
            ? payload.msg
            : translate('http.operationSuccess');
          notify(config, message, 'success');
          return payload.data;
        }
        return await throwBusinessError(
          payload,
          config,
          response.status,
          translate('http.apiRequestFailed'),
          replay,
        );
      },
    },
    shareRequest: false,
    statesHook: VueHook,
    timeout: requestTimeout,
  }) as AlovaInstanceType;

  const get: AlovaInstanceType['get'] = (url, config) =>
    instance.Get(url, config);
  const getWithMsg: AlovaInstanceType['getWithMsg'] = (url, config) =>
    instance.Get(url, { ...config, successMessageMode: 'message' });
  const post: AlovaInstanceType['post'] = (url, data, config) =>
    instance.Post(url, data, config);
  const postWithMsg: AlovaInstanceType['postWithMsg'] = (url, data, config) =>
    instance.Post(url, data, { ...config, successMessageMode: 'message' });
  const put: AlovaInstanceType['put'] = (url, data, config) =>
    instance.Put(url, data, config);
  const putWithMsg: AlovaInstanceType['putWithMsg'] = (url, data, config) =>
    instance.Put(url, data, { ...config, successMessageMode: 'message' });
  const deleteRequest: AlovaInstanceType['delete'] = (url, data, config) =>
    instance.Delete(url, data, config);
  const deleteWithMsg: AlovaInstanceType['deleteWithMsg'] = (
    url,
    data,
    config,
  ) => instance.Delete(url, data, { ...config, successMessageMode: 'message' });

  Object.assign(instance, {
    delete: deleteRequest,
    deleteWithMsg,
    get,
    getWithMsg,
    post,
    postWithMsg,
    put,
    putWithMsg,
  });

  return {
    handleUnauthorized,
    http: instance,
    setPlatformErrorHandler: (handler) => {
      platformErrorHandler = handler;
    },
    setUnauthorizedHandler: (handler) => {
      unauthorizedHandler = handler;
    },
  };
}
