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

import type { RuntimeSession } from './session.js';

import { axiosRequestAdapter } from '@alova/adapter-axios';
import {
  BusinessException,
  ContentTypeEnum,
  ImpossibleReturn401Exception,
  serializeQueryParams,
  UnauthorizedException,
} from '@mud/contracts/http';
import {
  AesEncryption,
  BaseAsymmetricEncryption,
  BaseSymmetricEncryption,
  BUSINESS_SUCCESS_CODE,
  decodeBase64,
  encodeBase64,
  randomStr,
  RsaEncryption,
  UNAUTHORIZED_CODE,
} from '@mud/foundation';
import { createAlova } from 'alova';
import VueHook from 'alova/vue';
import axios from 'axios';
import { isEmpty, isNull, merge } from 'lodash-es';

export interface RuntimeHttpOptions {
  apiBaseUrl: string;
  axiosInstance?: AxiosInstance;
  clientId: string;
  clientVersion: string;
  encryption?: {
    enabled: boolean;
    privateKey: string;
    publicKey: string;
  };
  getLocale: () => string;
  onUnauthorizedFailure?: (error: unknown) => void;
  requestTimeout?: number;
  session: RuntimeSession;
  showMessage: (message: RuntimeMessage) => void;
  translate: (key: string) => string;
}

export interface RuntimeHttp {
  handleUnauthorized: () => never;
  http: AlovaInstanceType;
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

export function createRuntimeHttp(options: RuntimeHttpOptions): RuntimeHttp {
  const {
    apiBaseUrl,
    axiosInstance,
    clientId,
    clientVersion,
    encryption,
    getLocale,
    onUnauthorizedFailure,
    requestTimeout = 10_000,
    session,
    showMessage,
    translate,
  } = options;

  let unauthorizedHandler: (() => Promise<void> | void) | null = null;
  let unauthorizedProcessing = false;
  let unauthorizedLocked = false;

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
    if (unauthorizedLocked || unauthorizedProcessing || !unauthorizedHandler) {
      throw new UnauthorizedException(message);
    }

    unauthorizedProcessing = true;
    void Promise.resolve()
      .then(() => unauthorizedHandler?.())
      .catch((error) => {
        if (error instanceof ImpossibleReturn401Exception) {
          unauthorizedLocked = true;
        }
        onUnauthorizedFailure?.(error);
      })
      .finally(() => {
        showMessage({ message, type: 'error' });
        unauthorizedProcessing = false;
      });

    throw new UnauthorizedException(message);
  };

  const checkStatus = (
    status: number | undefined,
    msg: string,
    config: RequestConfig,
  ) => {
    if (status === UNAUTHORIZED_CODE) {
      handleUnauthorized();
    }
    const messages: Record<number, string> = {
      400: 'ui.fallback.http.badRequest',
      403: 'ui.fallback.http.forbidden',
      404: 'ui.fallback.http.notFound',
      408: 'ui.fallback.http.requestTimeout',
    };
    const key = messages[status ?? 0] ?? 'ui.fallback.http.internalServerError';
    notify(config, msg || translate(key), 'error');
  };

  const asymmetricEncryption: BaseAsymmetricEncryption | undefined =
    encryption?.enabled && encryption.publicKey && encryption.privateKey
      ? new RsaEncryption({
          privateKey: encryption.privateKey,
          publicKey: encryption.publicKey,
        })
      : undefined;
  const symmetricEncryption: BaseSymmetricEncryption = new AesEncryption();

  const instance = createAlova({
    baseURL: apiBaseUrl,
    beforeRequest: (request) => {
      const config = request.config as RequestConfig;
      Object.assign(config, merge({}, defaultRequestConfig, config));
      config.headers ??= {};

      if (config.withToken && session.accessToken) {
        config.headers.Authorization = `Bearer ${session.accessToken}`;
      }
      const locale = getLocale().replace('-', '_');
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
      onError: (error, method) => {
        if (axios.isCancel(error)) {
          return Promise.reject(error);
        }
        const axiosError = error as AxiosError;
        const config = method.config as RequestConfig;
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
        if (networkMessage) {
          notify(config, networkMessage, 'error');
          return Promise.reject(error);
        }
        checkStatus(
          axiosError.response?.status,
          (axiosError.response?.data as undefined | { msg?: string })?.msg ??
            '',
          config,
        );
        return Promise.reject(error);
      },
      onSuccess: async (response, instance) => {
        const encryptKey = (response.headers ?? {})['encrypt-key'];
        if (encryptKey && asymmetricEncryption) {
          const secret = decodeBase64(asymmetricEncryption.decrypt(encryptKey));
          response.data = JSON.parse(
            symmetricEncryption.decrypt(
              response.data as unknown as string,
              secret,
            ),
          );
        }

        const config = instance.config as RequestConfig;
        if (config.isReturnNativeResponse) {
          if (
            config.responseType === 'blob' &&
            (response.headers['content-type'] as string | undefined)?.includes(
              'application/json',
            )
          ) {
            let payload: HttpResponse | undefined;
            try {
              payload = JSON.parse(
                await (response.data as unknown as Blob).text(),
              ) as HttpResponse;
            } catch {
              payload = undefined;
            }
            if (payload?.code === UNAUTHORIZED_CODE) {
              handleUnauthorized();
            }
            const message = payload?.msg ?? translate('http.apiRequestFailed');
            notify(config, message, 'error');
            throw new BusinessException(payload?.code ?? -1, message);
          }
          return response as AxiosResponse;
        }

        if (!config.isTransformResponse) {
          if (
            (response.headers['content-type'] as string | undefined)?.includes(
              'application/json',
            )
          ) {
            const payload = response.data as unknown as HttpResponse;
            if (
              payload &&
              typeof payload === 'object' &&
              Reflect.has(payload, 'code')
            ) {
              if (payload.code === UNAUTHORIZED_CODE) {
                handleUnauthorized();
              }
              if (config.responseType !== 'blob') {
                return payload;
              }
              response.data = JSON.parse(
                await (response.data as unknown as Blob).text(),
              );
            }
          } else {
            return response.data;
          }
        }

        const payload = response.data as HttpResponse | null | undefined;
        if (!payload) {
          throw new Error(translate('http.apiRequestFailed'));
        }
        if (
          Reflect.has(payload, 'code') &&
          payload.code === BUSINESS_SUCCESS_CODE
        ) {
          const message =
            isNull(payload.msg) || isEmpty(payload.msg)
              ? translate('http.operationSuccess')
              : payload.msg;
          notify(config, message, 'success');
          return payload.data;
        }
        if (payload.code === UNAUTHORIZED_CODE) {
          handleUnauthorized();
        }
        const message = payload.msg || translate('http.apiRequestFailed');
        notify(config, message, 'error');
        throw new BusinessException(payload.code, message);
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
    setUnauthorizedHandler: (handler) => {
      unauthorizedHandler = handler;
    },
  };
}
