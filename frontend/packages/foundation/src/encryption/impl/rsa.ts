import JSEncrypt from 'jsencrypt';

import { BaseAsymmetricEncryption } from '../base';

/**
 * RSA 实现（前端仅持有公钥，只用于包裹 AES 会话密钥）
 */
export class RsaEncryption extends BaseAsymmetricEncryption {
  override encrypt(str: string): string {
    const instance = new JSEncrypt();
    instance.setPublicKey(this.publicKey);
    const ret = instance.encrypt(str);
    if (ret === false) {
      throw new Error('RsaEncryption encrypt error');
    }
    return ret;
  }
}
