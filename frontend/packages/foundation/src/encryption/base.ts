export interface EncryptionOptions {
  /**
   * 公钥（前端仅持有公钥；私钥只存在于后端）
   */
  publicKey: string;
}

/**
 * 非对称加解密 抽象类
 * 提供基本的加密和解密功能接口
 */
export abstract class BaseAsymmetricEncryption {
  /**
   * 公钥
   */
  protected publicKey: string;

  /**
   * 构造函数
   * @param options 加解密选项（前端只持有公钥）
   */
  constructor(options: EncryptionOptions) {
    this.publicKey = options.publicKey;
  }

  /**
   * 加密方法
   * @param data 需要加密的数据
   * @returns 加密后的数据
   */
  abstract encrypt(data: string): string;
}

/**
 * 对称加解密抽象类
 */
export abstract class BaseSymmetricEncryption {
  /**
   * 解密方法
   * @param data 解密后的数据
   * @param key 密钥
   * @returns 解密后的原始数据
   */
  abstract decrypt(data: string, key: string): string;

  /**
   * 加密方法
   * @param data 需要加密的数据
   * @param key 密钥
   * @returns 加密后的数据
   */
  abstract encrypt(data: string, key: string): string;
}
