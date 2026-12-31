import type {
  Alova,
  AlovaGenerics,
  AlovaMethodCreateConfig,
  Method,
  RequestBody,
  RespondedAlovaGenerics,
} from 'alova';
import type { AxiosRequestConfig, AxiosResponse } from 'axios';

export * from './exception.js';
export {
  buildExportRequestConfig,
  EXPORT_TIMEOUT,
  serializeQueryParams,
} from './query.js';
export type { HttpResponse } from './type.js';

/** `isReturnNativeResponse` 开启时运行时返回的原生响应结构，供需要读取响应头的下载接口使用。 */
export type NativeResponse<T> = AxiosResponse<T>;

export type RuntimeAlovaGenerics = AlovaGenerics<
  unknown,
  unknown,
  RequestConfig,
  unknown,
  unknown
>;

export type RuntimeAlova = Alova<RuntimeAlovaGenerics>;

type RuntimeMethodConfig<Responded, Transformed> = AlovaMethodCreateConfig<
  RuntimeAlovaGenerics,
  Responded,
  Transformed
>;

type RuntimeMethod<Responded, Transformed> = Method<
  RespondedAlovaGenerics<RuntimeAlovaGenerics, Responded, Transformed>
>;

type GetMethod = <Responded = unknown, Transformed = unknown>(
  url: string,
  config?: RuntimeMethodConfig<Responded, Transformed>,
) => RuntimeMethod<Responded, Transformed>;

type WriteMethod = <Responded = unknown, Transformed = unknown>(
  url: string,
  data?: RequestBody,
  config?: RuntimeMethodConfig<Responded, Transformed>,
) => RuntimeMethod<Responded, Transformed>;

export type AlovaInstanceType = Omit<
  RuntimeAlova,
  | 'delete'
  | 'deleteWithMsg'
  | 'get'
  | 'getWithMsg'
  | 'post'
  | 'postWithMsg'
  | 'put'
  | 'putWithMsg'
> & {
  delete: WriteMethod;
  deleteWithMsg: WriteMethod;
  get: GetMethod;
  getWithMsg: GetMethod;
  post: WriteMethod;
  postWithMsg: WriteMethod;
  put: WriteMethod;
  putWithMsg: WriteMethod;
};

export type MessageMode = 'message' | 'modal' | 'none' | 'notification';

export interface RequestConfig extends AxiosRequestConfig {
  encrypt?: boolean;
  errorMessageMode?: MessageMode;
  expectedVersion?: number;
  idempotencyKey?: string;
  isReturnNativeResponse?: boolean;
  isTransformResponse?: boolean;
  skipUnauthorizedHandler?: boolean;
  successMessageMode?: MessageMode;
  withToken?: boolean;
}

export interface RuntimeMessage {
  message: string;
  mode?: 'message' | 'modal' | 'notification';
  type: 'error' | 'success';
}

export const ContentTypeEnum = {
  FORM_DATA: 'multipart/form-data;charset=UTF-8',
  FORM_URLENCODED: 'application/x-www-form-urlencoded;charset=UTF-8',
  JSON: 'application/json;charset=UTF-8',
} as const;
