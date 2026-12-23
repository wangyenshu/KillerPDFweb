// Replacements for types that .NET does not support in the browser, under the names used by the shared code. A using alias takes precedence
// over a type imported by a using directive, so the shared files need no changes. This file is compiled into both the engine and the app.
global using Aes = KillerPdf.Web.Crypto.Aes;
global using AesGcm = KillerPdf.Web.Crypto.AesGcm;
global using MD5 = KillerPdf.Web.Crypto.MD5;
global using X500DistinguishedName = KillerPdf.Web.Crypto.X500DistinguishedName;
global using X509BasicConstraintsExtension = KillerPdf.Web.Crypto.X509BasicConstraintsExtension;
global using X509Certificate2 = KillerPdf.Web.Crypto.X509Certificate2;
global using X509Certificate2Collection = KillerPdf.Web.Crypto.X509Certificate2Collection;
global using X509CertificateLoader = KillerPdf.Web.Crypto.X509CertificateLoader;
global using X509Chain = KillerPdf.Web.Crypto.X509Chain;
global using X509ChainElement = KillerPdf.Web.Crypto.X509ChainElement;
global using X509EnhancedKeyUsageExtension = KillerPdf.Web.Crypto.X509EnhancedKeyUsageExtension;
global using X509Extension = KillerPdf.Web.Crypto.X509Extension;
global using X509KeyUsageExtension = KillerPdf.Web.Crypto.X509KeyUsageExtension;
global using X509Store = KillerPdf.Web.Crypto.X509Store;
global using X509SubjectKeyIdentifierExtension = KillerPdf.Web.Crypto.X509SubjectKeyIdentifierExtension;
