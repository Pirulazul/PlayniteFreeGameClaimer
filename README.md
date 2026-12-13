# Playnite Free Game Claimer 0.2.20

[Historial de cambios](CHANGELOG.md)

Complemento genérico para Playnite 10 Desktop. La actualización conserva el identificador de la extensión, los ajustes y el historial de la versión 0.1.0.

## Idiomas

La interfaz usa el idioma de Playnite. Incluye español, inglés, francés, alemán, italiano y portugués (Brasil y Portugal). Playnite usa el inglés como respaldo. El país configurado para Epic y Steam sigue siendo independiente del idioma.

Para traducir la extensión, copia `Localization/en_US.xaml` con el nombre de la región de Playnite, conserva las claves y añade la región a las pruebas.

**Actualización desde la 0.2.19 o anterior**. Descarga el archivo `.pext` de GitHub y ábrelo con Playnite. El actualizador anterior rechaza las subcarpetas que contienen los idiomas. A partir de la 0.2.20 el actualizador admite estos recursos.

El panel, los ajustes y los diálogos usan los recursos de texto del tema activo de Playnite.

Epic también detecta los juegos revelados en su sorteo especial cuando el catálogo confirma el precio cero y proporciona una ficha de producto. Las fichas provisionales no generan avisos.

Las promociones finalizadas se eliminan del historial 24 horas después de su fin. La limpieza se ejecuta al iniciar Playnite y cada minuto mientras está abierto, aunque estén desactivadas las consultas programadas. Las promociones con un código guardado pendiente permanecen hasta confirmar el canje.

## Actualizaciones

En **Ajustes**, junto a **Buscar actualizaciones**, selecciona la **Acción por defecto** y guarda los cambios.

- **No detectar actualizaciones** desactiva la búsqueda al iniciar Playnite. La búsqueda manual sigue disponible y el aviso abre GitHub.
- **Detectar** es la opción predeterminada. Si GitHub publica una versión estable superior, pulsa el aviso para abrir la [página de versiones](https://github.com/Pirulazul/PlayniteFreeGameClaimer/releases).
- **Detectar e instalar** descarga el instalador oficial solo al pulsar el aviso. El complemento comprueba el tamaño, el SHA-256 publicado por GitHub, el identificador de la extensión y la versión del paquete. Después abre el instalador de Playnite. Confirma la instalación y reinicia cuando Playnite lo solicite.

La búsqueda de actualizaciones es independiente de las comprobaciones de ofertas. Si habías desactivado la búsqueda al iniciar Playnite, se conserva esa preferencia.

## Uso

1. Abre el archivo `.pext` con Playnite y reinicia cuando se solicite.
2. En la barra lateral, abre **Playnite Free Game Claimer**. El panel ofrece vistas para todas las ofertas, pendientes, historial y próximas promociones. **Ocultar en propiedad** solo afecta a lo que se muestra. El cambio se guarda inmediatamente y se conserva al reiniciar. Por defecto también se ven las promociones de juegos en propiedad.
3. En **Ajustes**, elige el país y habilita las tiendas. Epic, Steam y GOG vienen en modo manual. Prime Gaming e IndieGala se pueden activar en ese mismo panel. Las comprobaciones al inicio y cada seis horas se configuran por separado. El intervalo global admite de 1 a 168 horas.
4. En **Ajustes**, despliega una tienda para ver su estado de vinculación y la última consulta de esta sesión de Playnite. Pulsa **Abrir cuenta** para iniciar sesión. Steam también permite **Vincular sesión de Steam** para reutilizar la sesión existente. Completa cualquier requisito de inicio de sesión, CAPTCHA o verificación directamente en la página de la tienda.

Con **Comprobar al iniciar Playnite** activado, se verifican las sesiones y los catálogos de las tiendas habilitadas, aunque no haya ofertas nuevas. Un único aviso reúne las incidencias y permite abrir Ajustes. Se distinguen las sesiones cerradas, los tiempos de espera agotados y las respuestas que no permiten verificar el estado. Al desplegar una tienda en Ajustes o cerrar su ventana de cuenta, se consulta la sesión web. Steam compara la cuenta activa con la vinculada. **Sesión sin verificar** indica que la tienda no ha confirmado el estado. Esta consulta de sesión no reclama ofertas.

La segunda fila del panel reúne **Vincular ficha de destino**, **Marcar / desmarcar reclamación** y **Ajustes**. Durante las consultas el panel muestra **Comprobando tiendas…**.

**Comprobar** consulta los catálogos para detectar nuevas promociones y revisa solo las ofertas vigentes que aún no se hayan comprobado. Las comprobaciones al inicio y periódicas usan el mismo criterio. **Comprobar todos** vuelve a revisar todas las ofertas vigentes devueltas por las tiendas habilitadas. El resultado de la última revisión se conserva al reiniciar. Cambiar de modo o volver a vincular la cuenta habilita otra revisión. Ninguna de las dos acciones vuelve a emitir los avisos ya enviados para ese ciclo.

Al comparar los títulos de Prime Gaming con los de las tiendas se ignoran mayúsculas y diferencias de puntuación, como los dos puntos y los guiones. Se conservan las palabras, números y ediciones. Si falta el enlace de Epic, el complemento busca una ficha única en la tienda. **Comprobar** vuelve a buscar las fichas pendientes de juegos ya reclamados en Amazon tras la actualización. Si la búsqueda falla, usa **Comprobar todos** para repetirla o **Vincular ficha de destino** para indicar el enlace oficial. La propiedad requiere confirmación de la biblioteca de Epic.

**Manual** y **Automático** se refieren a la reclamación. Ambos admiten detección programada. **Desactivado** excluye la tienda de las consultas. Los procesos automáticos son experimentales y requieren activación explícita. Los intentos ambiguos quedan para revisión manual.

| Tienda | Detección | Propiedad y reclamación implementadas |
|---|---|---|
| Epic Games Store | Juegos, ediciones, lotes y DLC del catálogo público. Próximas promociones configurables. | Lee el estado de posesión de la ficha en la sesión de Epic cuando se puede verificar. Checkout manual. |
| Steam | Paquetes gratuitos para conservar, incluidos DLC. Hasta 150 candidatos por país. | Verificación por ID de aplicación o paquete, limitada a la cuenta vinculada. Manual o automática experimental. |
| GOG | Sorteos de la portada mediante el servicio de secciones. | Consulta los IDs de la cuenta en el navegador de Playnite cuando el catálogo proporciona ID de producto. Automática experimental si coincide además el banner vigente y se confirma el alta. |
| IndieGala | Catálogo web Freebies por UUID de producto. | Consulta la biblioteca web Showcase de la sesión activa de IndieGala. Reclamación manual o automática experimental. |
| Prime Gaming | Catálogo personalizado de juegos de Amazon Luna. | Reclamación manual y flujo automático experimental para Amazon Games y ofertas con código. Las vinculaciones a Epic se completan en la tienda. |

IndieGala revisa la biblioteca web Showcase con la sesión de Playnite. Busca los identificadores de producto, los enlaces oficiales de Freebies y, en filas sin identificador ni enlace, títulos coincidentes con una única oferta. Si faltan coincidencias, también consulta el servicio de colección y revisa las fichas pendientes sin repetir las solicitudes anteriores. En Ajustes se muestran las coincidencias de Showcase y el total confirmado, o el motivo por el que la consulta no se pudo completar. No hace falta sincronizar la biblioteca local.

La cobertura excluye fines de semana de prueba, free-to-play general, promociones móviles, ruletas y sorteos de claves. GOG se limita a su campaña de portada. En Steam e IndieGala pueden faltar las fechas.

## Propiedad e historial

- **Ya en propiedad** requiere confirmación en la sesión de la tienda que entrega el juego. La biblioteca local de Playnite queda fuera de esta decisión. Un juego que ya tienes en otra tienda puede generar su propio aviso.
- Las ofertas verificadas como ya en propiedad se mantienen en el panel y quedan fuera de los avisos. Cuando falta evidencia, el estado es **Propiedad sin verificar**. Las adquisiciones confirmadas se conservan en el historial.
- Cada ciclo tiene una identidad persistente por tienda e ID de oferta. Un ciclo nuevo puede avisar otra vez. Para ofertas sin fecha se requiere una ausencia confirmada en una consulta completa del mismo país. Luna devuelve un catálogo personalizado, así que las ausencias allí se consideran parciales. Los errores y las respuestas parciales mantienen el estado anterior.
- El historial se escribe antes de emitir un aviso para evitar duplicados tras reiniciar. Si Playnite se cierra entre ambas operaciones, el aviso puede perderse y la oferta permanece en el panel.
- El complemento reutiliza las sesiones del navegador de Playnite 10. Las contraseñas, cookies y tokens permanecen bajo gestión del navegador. La configuración de Steam conserva el identificador de la cuenta vinculada para detectar cambios.
- La sincronización opcional añade entradas locales para juegos completos cuya reclamación automática se confirme. Steam y las demás tiendas tienen controles separados, desactivados de fábrica. Una importación posterior con el complemento oficial de la tienda puede generar otra entrada en Playnite.

## Códigos de Prime Gaming

La columna **Destino** muestra la tienda que entrega el juego. Para Amazon Luna se usan los datos de la oferta, los enlaces e indicadores de su ficha y, si falta el destino, los anuncios oficiales de Luna del mes corriente y los tres anteriores. Los anuncios solo completan destinos de ofertas activas ya registradas con un título coincidente y una única tienda. También sirven para ofertas ya reclamadas cuya respuesta de Luna no aporta la ficha. Si falta una coincidencia fiable, se muestra **Por identificar en Luna**. Puedes elegir **Vincular ficha de destino** y pegar el enlace oficial para volver a comprobar la propiedad.

La columna **Propiedad** es independiente de la entrega del código. Amazon Games usa la confirmación de Luna. GOG compara un ID de producto, resuelto desde el catálogo mediante la ficha oficial o una coincidencia única de título, con la biblioteca de la sesión activa de GOG en Playnite. Epic consulta la ficha oficial y requiere coincidencia de título y una confirmación de biblioteca. Microsoft Store requiere una ficha reconocida y un indicador explícito de propiedad en su página. Cuando llega una confirmación de propiedad, la oferta sigue visible y se omiten el aviso y la reclamación automática.

Las ofertas de Legacy Games y las que carezcan de una identificación fiable, una sesión verificable o un indicador de propiedad concluyente muestran **Sin verificar**. Que Amazon haya entregado un código para otra tienda solo acredita esa entrega. Las comprobaciones con cuentas autenticadas de Epic, GOG y Microsoft quedan por validar de extremo a extremo.

Para GOG, Microsoft Store y Legacy Games, el complemento intenta recuperar el código desde la página de detalles de Luna. Si no puede leerlo, puedes guardarlo manualmente. **Pendientes** incluye estos códigos incluso si vence la promoción. **Copiar código** copia el valor al portapapeles. **Abrir canje** abre la página oficial de GOG o Microsoft sin incluir el código en la URL. Para Legacy Games abre la ficha de Luna que contiene el enlace específico de la promoción. **Confirmar canje** conserva el estado y elimina la copia cifrada del historial. Los códigos se protegen con Windows DPAPI para el usuario de Windows actual. El canje final en las tiendas externas se confirma manualmente.

## Compilación y pruebas

Usa Windows, el SDK de .NET y el Developer Pack de .NET Framework 4.6.2. El proyecto fija PlayniteSDK 6.13.0 y utiliza las dependencias suministradas por Playnite 10. Toolbox se instala con Playnite.

```powershell
dotnet build .\PlayniteFreeGameClaimer.csproj -c Release
.\Pack.ps1 -Toolbox 'C:\Playnite\Toolbox.exe'
dotnet build .\Tests\Smoke.csproj -c Release
.\Tests\bin\Release\net462\Smoke.exe
.\Tests\bin\Release\net462\Smoke.exe '.\dist\<nombre-del-paquete>.pext' es_ES
.\Tests\bin\Release\net462\Smoke.exe --live ES
```

La última orden consulta las cuatro fuentes públicas de forma anónima. La suite local cubre avisos, reinicios, consultas parciales, reaparición de ofertas, migración desde 0.1.0, catálogo de Luna simulado, protección de códigos y carga de controles del instalador. Amazon respondió HTTP 418 al sondeo anónimo de GraphQL. El catálogo autenticado, las reclamaciones y los canjes todavía requieren una prueba de extremo a extremo con cuentas reales.

Consulta [NOTICE.md](NOTICE.md) para créditos y avisos originales, y [LICENSE](LICENSE) para la GPL-3.0. Si redistribuyes el instalador, facilita también el código fuente correspondiente.

