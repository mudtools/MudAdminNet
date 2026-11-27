import { runtime } from '@/runtime';

/**
 * 发送短信验证码
 * @param phoneNumber 手机号
 * @returns void
 */
export function sendSmsCode(phoneNumber: string) {
  return runtime.http.get<void>('/resource/sms/code', {
    params: { phoneNumber },
  });
}

/**
 * 发送邮件验证码
 * @param email 邮箱
 * @returns void
 */
export function sendEmailCode(email: string) {
  return runtime.http.get<void>('/resource/email/code', {
    params: { email },
  });
}

/**
 * @param img 图片验证码 需要和base64拼接
 * @param captchaEnabled 是否开启
 * @param uuid 验证码ID
 */
export interface CaptchaResponse {
  captchaEnabled: boolean;
  img: string;
  uuid: string;
}

/**
 * 图片验证码
 * @returns resp
 */
export function captchaImage() {
  return runtime.http.get<CaptchaResponse>('/auth/code', {
    skipUnauthorizedHandler: true,
    withToken: false,
  });
}
