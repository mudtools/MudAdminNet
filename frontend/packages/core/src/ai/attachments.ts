import type {
  AiAttachmentKind,
  AiChatAttachment,
  AiUploadResult,
} from '@mud/contracts/ai';

import type { AiUploadProgress } from './client.js';

import { computed, reactive, ref } from 'vue';

/** 上传适配器：由各端注入（`/ai/attachment`、APP 原生选择器等） */
export type AiAttachmentUploader = (
  file: File,
  onProgress?: AiUploadProgress,
) => Promise<AiUploadResult>;

/** 允许的图片扩展名（与后端视觉模型能力对齐） */
const IMAGE_EXTENSIONS = new Set(['gif', 'jpeg', 'jpg', 'png', 'webp']);

/** 允许的文档扩展名（与后端 DocumentTextExtractor 对齐） */
const TEXT_EXTENSIONS = new Set([
  'csv',
  'docx',
  'json',
  'log',
  'markdown',
  'md',
  'pdf',
  'txt',
  'xlsx',
  'xml',
  'yaml',
  'yml',
]);

/** 单文件上限（与后端 Ai:Attachment:MaxBytes 默认值一致；最终以服务端校验为准） */
const MAX_ATTACHMENT_BYTES = 10 * 1024 * 1024;

/** 单轮图片张数上限（与后端 Ai:Attachment:MaxImages 默认值一致） */
const MAX_IMAGES_PER_MESSAGE = 4;

/** 页面内待发送附件（上传中的也保留，便于失败提示与移除） */
export interface AiPendingAttachment {
  /** 本地临时标识（同一文件可重复选择，不能用 ossId 当 key） */
  uid: string;
  name: string;
  kind: AiAttachmentKind;
  mimeType?: string;
  /** 上传成功后的 OSS 主键（字符串：雪花 ID 超过 JS 安全整数） */
  ossId?: string;
  /** 上传返回的访问地址（仅本次会话内用于缩略图预览，不落库） */
  url?: string;
  status: 'error' | 'ready' | 'uploading';
  error?: string;
  /** 上传进度 0-100（底层不支持进度时恒为 0，UI 只展示"上传中"） */
  progress: number;
  /** 原始文件：仅内存持有，用于失败后重试，不随消息提交 */
  file?: File;
}

let sequence = 0;
function nextUid() {
  sequence += 1;
  return `att-${Date.now()}-${sequence}`;
}

function extensionOf(name: string) {
  const index = name.lastIndexOf('.');
  return index < 0 ? '' : name.slice(index + 1).toLowerCase();
}

/** 判定附件类型；不支持的扩展名返回 null */
export function resolveAttachmentKind(name: string): AiAttachmentKind | null {
  const extension = extensionOf(name);
  if (IMAGE_EXTENSIONS.has(extension)) {
    return 'image';
  }
  if (TEXT_EXTENSIONS.has(extension)) {
    return 'text';
  }
  return null;
}

/**
 * 对话附件选择与上传（docs/需求说明-05-AI.md）：
 * 先走现有 OSS 上传拿 ossId，再把元数据随消息提交；服务端校验归属后重取内容。
 * 上限由后端决定，这里只做"扩展名/数量"即时反馈，避免上传后才报错。
 */
export function useAiAttachments(upload: AiAttachmentUploader) {
  const items = ref<AiPendingAttachment[]>([]);
  const uploading = computed(() =>
    items.value.some((item) => item.status === 'uploading'),
  );
  const ready = computed(() =>
    items.value.filter((item) => item.status === 'ready'),
  );

  function warn(name: string, error: string) {
    items.value.push({
      uid: nextUid(),
      name,
      kind: 'text',
      status: 'error',
      error,
      progress: 0,
    });
  }

  /** 执行一次上传并把结果写回条目（add 与 retry 共用） */
  async function uploadInto(pending: AiPendingAttachment, file: File) {
    pending.status = 'uploading';
    pending.error = undefined;
    pending.progress = 0;
    try {
      const result = await upload(file, (percent) => {
        pending.progress = percent;
      });
      pending.ossId = result.ossId;
      pending.url = result.url;
      pending.name = result.fileName || pending.name;
      pending.progress = 100;
      pending.status = 'ready';
      return true;
    } catch (caught) {
      pending.status = 'error';
      pending.progress = 0;
      pending.error =
        caught instanceof Error ? caught.message : '附件上传失败，请重试';
      return false;
    }
  }

  /**
   * 选择一个文件：校验类型与数量 → 上传 → 记录 ossId。
   * 返回 false 表示未加入（类型不支持/已达上限），由调用方决定是否提示。
   */
  async function add(file: File, maxFiles: number): Promise<boolean> {
    const kind = resolveAttachmentKind(file.name);
    if (!kind) {
      warn(
        file.name,
        '仅支持 txt/md/csv/json/log/docx/xlsx/pdf 与 png/jpg/webp/gif',
      );
      return false;
    }
    if (file.size > MAX_ATTACHMENT_BYTES) {
      warn(file.name, '单个附件不能超过 10MB');
      return false;
    }
    const usable = items.value.filter((item) => item.status !== 'error');
    if (usable.length >= maxFiles) {
      warn(file.name, `最多上传 ${maxFiles} 个附件`);
      return false;
    }
    if (
      kind === 'image' &&
      usable.filter((item) => item.kind === 'image').length >=
        MAX_IMAGES_PER_MESSAGE
    ) {
      warn(file.name, `最多上传 ${MAX_IMAGES_PER_MESSAGE} 张图片`);
      return false;
    }

    // 必须是响应式代理：uploadInto 直接改这个对象，裸对象写入数组后
    // 模板与 computed 读的是代理、回调改的是原始对象，状态/进度不会触发更新。
    const pending = reactive<AiPendingAttachment>({
      uid: nextUid(),
      name: file.name,
      kind,
      mimeType: file.type || undefined,
      status: 'uploading',
      progress: 0,
      file,
    });
    items.value.push(pending);
    return await uploadInto(pending, file);
  }

  /** 失败重试：只对"上传失败且有原始文件"的条目生效（弱网断流不必重选文件） */
  async function retry(uid: string): Promise<boolean> {
    const pending = items.value.find((item) => item.uid === uid);
    if (!pending || pending.status !== 'error' || !pending.file) {
      return false;
    }
    return await uploadInto(pending, pending.file);
  }

  function remove(uid: string) {
    items.value = items.value.filter((item) => item.uid !== uid);
  }

  function clear() {
    items.value = [];
  }

  /** 转为请求体附件（只取上传成功的；已经带 name/mimeType） */
  function toRequestAttachments(): AiChatAttachment[] {
    return ready.value
      .filter((item) => item.ossId)
      .map((item) => ({
        kind: item.kind,
        ossId: item.ossId as string,
        name: item.name,
        mimeType: item.mimeType ?? null,
      }));
  }

  return {
    items,
    uploading,
    ready,
    add,
    retry,
    remove,
    clear,
    toRequestAttachments,
  };
}
