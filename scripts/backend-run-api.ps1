# MudAdmin Api 本地运行脚本（Windows PowerShell 5.1+ / PowerShell 7+）
# 由 backend-run-api.bat 转写；backend-run-api.bat 保留为单行启动器。

# Publish output is layered by TFM (publish\<Config>\<TFM>\api), so net10.0 is required.
$ApiDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\backend\publish\Debug\net10.0\api'))

# Dev-only field-encryption key (UTF-8 32 bytes), same value as
# appsettings.Shared.Development.json. Published output never ships dev config,
# so local runs must inject it via env var or startup self-check aborts
# (Encryption:Enabled=true but Encryption:Password is empty).
$env:Encryption__Password = 'mudadmin-encrypt-key-0123456789a'

# Dev-only JWT signing key (>=32 bytes), same value as appsettings.Shared.Development.json.
# The JWT bearer handler is built on first request; without a valid key every request
# (including [AllowAnonymous] /install/* used by the install wizard) fails HTTP 500.
$env:Jwt__IssuerSigningKey = 'dev-only-jwt-signing-key-do-not-use-in-production-0123456789'

# Dev-only RSA private key for ApiDecrypt (request-body decryption), same key pair as
# frontend admin/.env.development VITE_GLOB_RSA_PUBLIC_KEY. The Local environment loads
# only appsettings.json where ApiDecrypt:Enabled=false, while the frontend dev build
# encrypts the login body; without this the ciphertext fails model binding as HTTP 400.
$env:ApiDecrypt__Enabled = 'true'
$env:ApiDecrypt__PrivateKey = 'MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQCvCzoj3XIfuE57AiRh/6K4O2Zm0g+gIvMCVbh0N6rsAhR04XvmB4mZGGwe12U6tjxDnVJ9zRa9Cy/SE8WyihowR16ohEn4KKZfkg9qatTuR3wcSICD2rZ+RN4VWiK+Vdrq8fwhsai03c0Z+dWu/yIT40UL+ElOQTfrCi35R672fIP5oqeUza2lnpX+iL/liFxiDx74mGm9JoF6PcOL8kxMkso/YXp3PDEVelLhcJvjKTI8QYK5e8/3il5mwngRWaaevNZjl21YJqwP4HhCzNmjXN9Hcl17BuD0KXNM/3/0s4GNkmbjVwP4gWaVlvR2y3TBN7gmKGOpkuP6uB+hxViVAgMBAAECggEAGWTMEPLpwP9IZ2D2rT7cONTpNKZpvOYFEgQkh7uhsK5WkGQ7yLG0PQEFgm3mEh/o2zhCBN0RXOh4DgZvSkjtpq5b5Z+XaYhgJoI2eU45SL4XG7VK65X5npTYEQnr+2fSI/5qAOtYmbCJtih/3uzFYVQ5qpRg8hjVB2SJKd5D3B8TFPU/F7z7Zkn+wTjeKTgzZjqzgJJPEmmeD5h56IxWiuUfOlC+MxU+BzDHQEIqEyIarGjmP1AnArl8pvLzFjV+A85pzwNJAU9VKHXFh9fmT3eIOYaI4ykNMD1NL3+71ZdaOo0UzFbT638gENwsIRwLI95bYNu2aeNEnVQoVeODSwKBgQD2oDRcQRf5SelvXIXxjNAaDDhmXq7oMpGZv+C6kScAT2PnbQOk307RhGyfRfSZAsZIcPHn+MbnAIwb8duNxLJ5OP1sCcQtm1CvUS8Bgb8GzHmbmrbfMSRWqDvTPjSJZNMRqh5Zar+oIT2DsgUGccvGew76+ERUGdSN+OHmas1MtwKBgQC1sn5as8REkTL9KSnMVpU2KqWFVwvVPDVHHxfO1QKZwkA8kXLPNAT8CTrfKMuAaVdajAF18GVA/VWZBpwj9RnE0mWBjLn6dEY+PBp9S0fz8trRXzERitGie1vc3MC45Hk4fZjTBEDrQQsOmpgHYFdHNAm2pNWicNPSrCaNmZOREwKBgHEKl1VdxLZPyX5wozhHOa9mwIcziOoHG7OkPkZld8HtobYWwp/UdxUTpJIQh3+GxQm5MzgHUGvbVV0Nq3u8l612kLnvdAsPcJkbFfeT19Iu8OKAtKdyp9xMejdmAMClBRXIquaDRluy+LYfZ6w/ho5wIzqnhvIhcMquNCTf+T/bAoGAFgsstzZeFm+DPyGSV58dhS/RWwb/gYRHdnR4P/ip0xu1DWQcCLVn8WfxQ4fAgLjHB047EyLyNdtGWkVqBhbDZJSeCgSXv6IBr6U9FXxfo2IQWBxzaIxt+Id80qPZodTePBNIyjkW4zPF8qSg0yxGCnZuw0DmRknn+QQ3vTAnrg8CgYEAwBT4QkkYEXG0MaVgoV4rxgPLRTLvpiXVwOua+BQLD0UGVfkuGOPCDUrLSH6meaCZngZEgg4jThc8MnNxjIPiImN8XLkMePJVLRoQuTIGlLUyOBBu4G0J2oEif+TDviWcT14ZnHPrz6s8RURm5HTHvCofkE9jffS4Uf6FRZN8cK8='

if (-not (Test-Path (Join-Path $ApiDir 'MudAdmin.Api.exe'))) {
    Write-Host "[ERROR] Publish output not found: $ApiDir\MudAdmin.Api.exe" -ForegroundColor Red
    Write-Host 'Please run backend-publish.bat (or backend-publish.ps1) first.'
    exit 1
}

# Run from the api directory so the host content root resolves there
# (appsettings.json, Oss:RootPath, appsettings.Install.json all live there).
Set-Location $ApiDir
& .\MudAdmin.Api.exe --environment Local
