# ADR-0011 — Las habilidades piden los secretos por nombre

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

Las habilidades de base de datos, HTTP y SSH necesitan secretos: contraseñas, tokens y cadenas de
conexión. Hasta ahora el anfitrión leía variables de entorno y pasaba los valores ya resueltos en
las opciones de cada habilidad. Con eso:

- Solo había un almacén posible, las variables de entorno. No se podía guardar servidores con su
  usuario y contraseña en un fichero cifrado, ni usar un gestor de secretos.
- Un valor se leía una sola vez, al arrancar. Una contraseña rotada pedía reiniciar.
- Cada anfitrión repetía la lectura de variables a su manera.

Dónde se guardan los secretos es una decisión de la aplicación (del despliegue), no de la librería.

## Decisión

1. **Abstracción en el núcleo:** `aLX.IA.Secrets.ISecretResolver`, con un único método
   `GetSecretAsync(nombre)`, que devuelve el valor o `null`. Un nombre es configuración, como
   `vps-prod/password`; puede salir en un log. Un valor nunca: ni en la auditoría, ni en los errores,
   ni en lo que ve el modelo.
2. **Las habilidades piden por nombre**, en el momento de cada llamada:
   - Base de datos: `DatabaseTarget.PasswordSecret`. Npgsql lo pide al abrir cada conexión física, y
     la cadena de conexión va sin contraseña.
   - HTTP: `HttpTarget.HeaderSecrets`, de la cabecera al nombre del secreto.
   - SSH: `SshTarget.PasswordSecret` y `PassphraseSecret`.

   Cada opción de habilidad tiene `Secrets`, el almacén, que por defecto son las variables de
   entorno. Si falta un secreto, la llamada falla con `secret_missing`, que nombra el destino pero
   no el secreto.
3. **Implementaciones incluidas:**
   - `EnvironmentSecretResolver` (la de por defecto). Pasa el nombre a mayúsculas y cambia lo que no
     sea letra o dígito por `_`, con un prefijo opcional: `vps-prod/password` se lee de
     `VPS_PROD_PASSWORD`.
   - `ConfigurationSecretResolver`. Lee de cualquier `IConfiguration`, y la `/` del nombre separa
     secciones. Con ella vale cualquier proveedor de configuración de .NET: Azure Key Vault, user
     secrets o un JSON descifrado.
   - `ChainedSecretResolver`. Pregunta a varios almacenes en orden y se queda con el primer valor.
4. **Compatibilidad:** los valores literales (`ConnectionString` con contraseña, `Headers`,
   `Password`, `PrivateKeyPassphrase`) siguen funcionando. En la configuración de los anfitriones,
   los antiguos `*Variable` son sinónimos de los nuevos `*Secret`, porque el nombre de una variable
   de entorno también es un nombre de secreto.
5. **Fichero cifrado en los anfitriones de ejemplo:** la opción `SecretsFile` apunta a un JSON con
   los secretos por nombre, que se consulta antes que las variables de entorno. Se lee una vez, como
   flujo, y nunca se escribe. La librería no descifra nada: en Linux se recomienda **sops con age**.
   `sops exec-file` descifra a una tubería con nombre que solo vive mientras corre el proceso, y el
   fichero cifrado sí se puede versionar.

   ```bash
   sops exec-file secretos.enc.json 'dotnet aLX.IA.McpServer.dll --SecretsFile {}'
   ```

   `sops exec-env` sirve igual, poniendo los secretos como variables de entorno.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Seguir con valores resueltos por el anfitrión | Nada que cambiar | Un único almacén; sin rotación sin reiniciar | No responde a la pregunta del fichero cifrado |
| Cifrado propio en la librería (AES con clave en otra variable) | Un único fichero sin herramientas externas | Criptografía y gestión de claves propias que mantener; la clave acaba en otra variable | sops y age ya lo resuelven, con auditoría y rotación de claves |
| ASP.NET Data Protection o DPAPI | Integrado en .NET | DPAPI solo existe en Windows, y el destino principal es Linux; Data Protection añade un anillo de claves que custodiar | Puede ser otro `ISecretResolver` si hace falta |
| Pasar `IConfiguration` a las habilidades | Sin abstracción nueva | Ata el núcleo a la configuración y no permite almacenes asíncronos (Vault) | La interfaz es más pequeña y admite los dos casos |

## Consecuencias

- **Positivas:**
  - El almacén se cambia sin tocar las habilidades.
  - Un secreto rotado se usa en la siguiente llamada.
  - Los servidores pueden vivir en un fichero cifrado versionable: la configuración sin secretos y
    los secretos en `secretos.enc.json`.
- **Negativas / coste:**
  - Hay una consulta al almacén por llamada; con variables de entorno o un fichero ya leído, su
    coste es nulo.
  - La cadena de conexión completa como secreto se sigue resolviendo una sola vez, al arrancar,
    porque el origen de datos de Npgsql se construye una vez.
- **Riesgos y mitigaciones:**
  - Un almacén caído hace fallar las llamadas con `secret_missing`, no con un error que revele
    nada.
  - Los anfitriones avisan al arrancar de los secretos que faltan.
- **Puertas que abre o cierra:**
  - Abre almacenes de equipo (Vault, Bitwarden Secrets Manager o KeePass por su CLI) como nuevas
    implementaciones de `ISecretResolver`.

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0008](./ADR-0008-habilidad-de-base-de-datos.md) ·
  [ADR-0009](./ADR-0009-habilidad-http.md) ·
  [ADR-0010](./ADR-0010-habilidad-ssh.md)
- [sops](https://github.com/getsops/sops) · [age](https://github.com/FiloSottile/age)
