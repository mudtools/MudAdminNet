export interface HandlerNameFeedback {
  handlerName?: null | string;
  storageId: string;
}

export type HandlerNameResolver = (
  flags: string[],
) => Promise<HandlerNameFeedback[]>;

export interface AttachmentInfo {
  name: string;
  url: string;
}

export type AttachmentResolver = (
  fileIds: string[],
) => Promise<AttachmentInfo[]>;
