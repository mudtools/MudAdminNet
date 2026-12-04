import CryptoJS from 'crypto-js';

import { BaseSymmetricEncryption } from '../base';

/** CBC 模式 IV 长度（字节）；密文载荷格式为 Base64(IV ‖ CipherText) */
const IV_BYTE_LENGTH = 16;

/**
 * AES 实现（CBC + 每次随机 IV，PKCS7 填充）。
 *
 * 线协议：Base64(IV ‖ CipherText)，IV 为 16 字节随机数，随密文一起传输。
 * 不使用 ECB：ECB 会让相同明文块产生相同密文块，JSON 请求体容易暴露结构。
 */
export class AesEncryption extends BaseSymmetricEncryption {
  override decrypt(data: string, key: string): string {
    // 必须格式化字符串才能正常使用
    const aesKey = CryptoJS.enc.Utf8.parse(key);
    const payload = CryptoJS.enc.Base64.parse(data);
    if (payload.sigBytes <= IV_BYTE_LENGTH) {
      throw new Error('AES 密文缺少 IV 前缀或长度不足');
    }
    const iv = CryptoJS.lib.WordArray.create(
      payload.words.slice(0, IV_BYTE_LENGTH / 4),
      IV_BYTE_LENGTH,
    );
    const ciphertext = CryptoJS.lib.WordArray.create(
      payload.words.slice(IV_BYTE_LENGTH / 4),
      payload.sigBytes - IV_BYTE_LENGTH,
    );
    const decrypted = CryptoJS.AES.decrypt(
      CryptoJS.lib.CipherParams.create({ ciphertext }),
      aesKey,
      {
        iv,
        mode: CryptoJS.mode.CBC,
        padding: CryptoJS.pad.Pkcs7,
      },
    );
    return decrypted.toString(CryptoJS.enc.Utf8);
  }

  override encrypt(data: string, key: string): string {
    // 必须格式化字符串才能正常使用
    const aesKey = CryptoJS.enc.Utf8.parse(key);
    const iv = CryptoJS.lib.WordArray.random(IV_BYTE_LENGTH);
    const encrypted = CryptoJS.AES.encrypt(data, aesKey, {
      iv,
      mode: CryptoJS.mode.CBC,
      padding: CryptoJS.pad.Pkcs7,
    });
    return iv
      .clone()
      .concat(encrypted.ciphertext)
      .toString(CryptoJS.enc.Base64);
  }
}
