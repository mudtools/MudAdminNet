import CryptoJS from 'crypto-js';

const RANDOM_ALPHABET =
  '0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ';

const RANDOM_CHARSET_LIMIT = 256 - (256 % RANDOM_ALPHABET.length);

/**
 * 密码学安全随机字符串。
 *
 * 用于生成 AES 会话密钥，必须使用 `crypto.getRandomValues`；
 * `Math.random` 是可预测的伪随机源，会让传输加密形同虚设。
 */
export function randomStr(length = 32) {
  const bytes = new Uint8Array(length * 2);
  let result = '';
  while (result.length < length) {
    crypto.getRandomValues(bytes);
    for (const byte of bytes) {
      // 拒绝采样，避免取模引入分布偏差
      if (byte >= RANDOM_CHARSET_LIMIT) continue;
      result += RANDOM_ALPHABET[byte % RANDOM_ALPHABET.length];
      if (result.length === length) break;
    }
  }
  return result;
}

/**
 * base64编码
 * @param str
 * @returns base64编码
 */
export function encodeBase64(str: string) {
  return CryptoJS.enc.Base64.stringify(CryptoJS.enc.Utf8.parse(str));
}

/**
 * 解码base64
 */
export function decodeBase64(str: string) {
  return CryptoJS.enc.Base64.parse(str).toString(CryptoJS.enc.Utf8);
}
