---
name: ingrata-stitch-redesign
description: Adapta las referencias de Stitch al frontend Angular de Inventario Ingrata preservando sus flujos, permisos y datos reales.
---

# Rediseño Stitch de Inventario Ingrata

Usa este proceso al adaptar una pantalla exportada por Stitch al frontend Angular del proyecto.

## Fuentes visuales

1. Lee primero `nocturne_ops/DESIGN.md`.
2. Revisa `screen.png` para entender composición, jerarquía, densidad y comportamiento responsive.
3. Consulta `code.html` únicamente para identificar colores, tamaños, espaciado, estados y detalles de interacción.
4. Trata las capturas de escritorio y móvil como referencias complementarias, no como implementaciones independientes.

## Adaptación a la aplicación

- Adapta el diseño a los componentes, rutas, formularios y servicios Angular existentes.
- Implementa los estilos dentro del proyecto y conserva los contratos actuales de la API.
- Usa exclusivamente datos reales de la API. No traslades datos de ejemplo, cambios directos del DOM ni roles simulados.
- No uses el HTML estático como página final ni incorpores dependencias por CDN del export.
- Conserva la paleta clara, los acentos verde pino, las tablas legibles y los controles secundarios agrupados.
- Aplica transiciones cortas al desplegar filtros y paneles e incluye una alternativa sin animación mediante `prefers-reduced-motion`.

## Identidad de productos

- Usa un solo ícono por categoría: todas las botellas de licor comparten el ícono de botella y todos los refrescos el de lata.
- Usa el ícono de caja para categorías sin un ícono definido.
- Mantén siempre visibles el nombre y la presentación o unidad del producto.
- Para perfiles, muestra el nombre y usa iniciales cuando se necesite un avatar.

## Alcance funcional

- Contrasta cada control del prototipo con los modelos, endpoints y permisos que realmente soporta la aplicación.
- Omite saldos por ubicación, umbrales, alertas de stock y ajustes rápidos de cantidad mientras no estén implementados.
- No presentes controles inactivos o simulados para capacidades futuras.
- Mantén campos, validaciones, estados y flujos existentes aunque su disposición visual cambie.

## Flujo futuro de Barra

- La acción principal del futuro flujo de Barra será `Escanear producto`.
- Cada lectura válida registrará una salida automáticamente y mostrará el resultado sin confirmación manual por unidad.
- La recepción por escaneo tendrá su propio modo.
- El registro manual permanecerá como acción secundaria para los roles autorizados.
- No implementes ni simules este flujo hasta que el paso correspondiente incluya cámara, API y manejo de errores reales.

## Permisos

- Aplica los permisos vigentes del proyecto tanto a la navegación como a las acciones de cada pantalla.
- Oculta las acciones que el rol no puede ejecutar; no confíes sólo en deshabilitarlas.
- Si una referencia propone permisos distintos a los del frontend o backend, conserva el comportamiento vigente y reporta la discrepancia para corregirla por separado.

## Verificación

- Comprueba carga, lista vacía, búsqueda sin resultados y errores con mensajes breves.
- Verifica navegación por teclado, foco visible, nombres accesibles y áreas táctiles suficientes.
- Revisa como mínimo 390 px y 1280 px.
- Ejecuta el build del frontend y `git diff --check` antes de entregar.
