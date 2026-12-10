# Playnite Free Game Claimer 0.2.0

Complemento genérico para Playnite 10 Desktop. Interfaz en español o inglés. La actualización conserva el identificador de la extensión, los ajustes y el historial de la versión 0.1.0.

## Uso

1. Abre el archivo `.pext` con Playnite y reinicia cuando se solicite.
2. En la barra lateral, abre **Playnite Free Game Claimer**. El panel ofrece vistas para todas las ofertas, pendientes, historial y próximas promociones. **Ocultar en propiedad** afecta a lo que se muestra. Por defecto también se ven las promociones de juegos en propiedad.
3. En **Ajustes**, elige el país y habilita las tiendas. Epic, Steam y GOG vienen en modo manual. Prime Gaming e IndieGala se pueden activar en ese mismo panel. Las comprobaciones al inicio y cada seis horas se configuran por separado. El intervalo global admite de 1 a 168 horas.
4. Si necesitas iniciar sesión, elige la tienda en el selector y pulsa **Abrir cuenta**. Steam también permite **Vincular sesión de Steam** para reutilizar la sesión existente. Completa cualquier requisito de inicio de sesión, CAPTCHA o verificación directamente en la página de la tienda.

**Manual** y **Automático** se refieren a la reclamación. Ambos admiten detección programada. **Desactivado** excluye la tienda de las consultas. Los procesos automáticos son experimentales y requieren activación explícita. Los intentos ambiguos quedan para revisión manual.

| Tienda | Detección | Propiedad y reclamación implementadas |
|---|---|---|
| Epic Games Store | Juegos, ediciones, lotes y DLC del catálogo público. Próximas promociones configurables. | Lee el estado de posesión de la ficha en la sesión de Epic cuando se puede verificar. Checkout manual. |
| Steam | Paquetes gratuitos para conservar, incluidos DLC. Hasta 150 candidatos por país. | Verificación por ID de aplicación o paquete, limitada a la cuenta vinculada. Manual o automática experimental. |
| GOG | Sorteos de la portada mediante el servicio de secciones. | Consulta los IDs de la cuenta en el navegador de Playnite cuando el catálogo proporciona ID de producto. Automática experimental si coincide además el banner vigente y se confirma el alta. |
| IndieGala | Catálogo web Freebies por UUID de producto. | Manual o automática experimental mediante el formulario oficial. La respuesta del servidor puede indicar que el juego ya estaba en la biblioteca. |
| Prime Gaming | Catálogo personalizado de juegos de Amazon Luna. | Reclamación manual y flujo automático experimental para Amazon Games y ofertas con código. Las vinculaciones a Epic se completan en la tienda. |

La cobertura excluye fines de semana de prueba, free-to-play general, promociones móviles, ruletas y sorteos de claves. GOG se limita a su campaña de portada. En Steam e IndieGala pueden faltar las fechas.

## Propiedad e historial

- **Ya en propiedad** requiere confirmación en la sesión de la tienda que entrega el juego. La biblioteca local de Playnite queda fuera de esta decisión. Un juego que ya tienes en otra tienda puede generar su propio aviso.
- Las ofertas verificadas como ya en propiedad se mantienen en el panel y quedan fuera de los avisos. Cuando falta evidencia, el estado es **Propiedad sin verificar**. Las adquisiciones confirmadas se conservan en el historial.
- Cada ciclo tiene una identidad persistente por tienda e ID de oferta. Un ciclo nuevo puede avisar otra vez. Para ofertas sin fecha se requiere una ausencia confirmada en una consulta completa del mismo país. Luna devuelve un catálogo personalizado, así que las ausencias allí se consideran parciales. Los errores y las respuestas parciales mantienen el estado anterior.
- El historial se escribe antes de emitir un aviso para evitar duplicados tras reiniciar. Si Playnite se cierra entre ambas operaciones, el aviso puede perderse y la oferta permanece en el panel.
- El complemento reutiliza las sesiones del navegador de Playnite 10. Las contraseñas, cookies y tokens permanecen bajo gestión del navegador. La configuración de Steam conserva el identificador de la cuenta vinculada para detectar cambios.
- La sincronización opcional añade entradas locales para juegos completos cuya reclamación automática se confirme. Steam y las demás tiendas tienen controles separados, desactivados de fábrica. Una importación posterior con el complemento oficial de la tienda puede generar otra entrada en Playnite.

## Códigos de Prime Gaming

La columna **Destino** identifica Amazon Games, GOG, Epic, Microsoft Store o Legacy Games cuando Amazon lo indica. Cuando Luna ya ha entregado una oferta para otra tienda, esa respuesta solo acredita la entrega en Amazon. La detección automática de propiedad en el destino de esas ofertas depende de poder identificar el juego en esa tienda y queda pendiente en esta versión.

Para GOG, Microsoft Store y Legacy Games, el complemento intenta recuperar el código desde la página de detalles de Luna. Si no puede leerlo, puedes guardarlo manualmente. **Pendientes** incluye estos códigos incluso si vence la promoción. **Copiar código** copia el valor al portapapeles. **Abrir canje** abre la página oficial de GOG o Microsoft sin incluir el código en la URL. Para Legacy Games abre la ficha de Luna que contiene el enlace específico de la promoción. **Confirmar canje** conserva el estado y elimina la copia cifrada del historial. Los códigos se protegen con Windows DPAPI para el usuario de Windows actual. El canje final en las tiendas externas se confirma manualmente.

## Compilación y pruebas

Usa Windows, el SDK de .NET y el Developer Pack de .NET Framework 4.6.2. El proyecto fija PlayniteSDK 6.13.0 y utiliza las dependencias suministradas por Playnite 10. Toolbox se instala con Playnite.

```powershell
dotnet build .\PlayniteFreeGameClaimer.csproj -c Release
.\Pack.ps1 -Toolbox 'C:\Playnite\Toolbox.exe'
dotnet build .\Tests\Smoke.csproj -c Release
.\Tests\bin\Release\net462\Smoke.exe
.\Tests\bin\Release\net462\Smoke.exe '.\dist\<nombre-del-paquete>.pext'
.\Tests\bin\Release\net462\Smoke.exe --live ES
```

La última orden consulta las cuatro fuentes públicas de forma anónima. La suite local cubre avisos, reinicios, consultas parciales, reaparición de ofertas, migración desde 0.1.0, catálogo de Luna simulado, protección de códigos y carga de controles del instalador. Amazon respondió HTTP 418 al sondeo anónimo de GraphQL. El catálogo autenticado, las reclamaciones y los canjes todavía requieren una prueba de extremo a extremo con cuentas reales.

Consulta [NOTICE.md](NOTICE.md) para créditos y avisos originales, y [LICENSE](LICENSE) para la GPL-3.0. Si redistribuyes el instalador, facilita también el código fuente correspondiente.

