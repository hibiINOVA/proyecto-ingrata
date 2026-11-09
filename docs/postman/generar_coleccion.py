"""Regenera la coleccion Postman y su entorno desde docs/openapi.json.

Uso:  python3 docs/postman/generar_coleccion.py
Salida: docs/postman/InventarioIngrata.postman_collection.json
        docs/postman/InventarioIngrata.postman_environment.json
Deterministico: misma entrada de OpenAPI -> misma coleccion.
"""
import json
import os
import uuid
from collections import OrderedDict

BASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # docs/
SRC = os.path.join(BASE, "openapi.json")
OUT_DIR = os.path.join(BASE, "postman")
COLL_PATH = f"{OUT_DIR}/InventarioIngrata.postman_collection.json"
ENV_PATH = f"{OUT_DIR}/InventarioIngrata.postman_environment.json"

doc = json.load(open(SRC), object_pairs_hook=OrderedDict)
schemas = doc["components"].get("schemas", {})

TAG_NOMBRE = {
    "Autenticacion": "01 Autenticacion",
    "Auth": "01 Autenticacion",
    "Usuarios": "02 Usuarios",
    "Catalogo": "03 Catalogo",
    "Productos": "03 Catalogo",
    "Categorias": "03 Catalogo",
    "Marcas": "03 Catalogo",
    "Movimientos": "04 Movimientos",
    "Dashboard": "05 Consultas",
    "Bitacora": "05 Consultas",
    "Salud": "06 Salud",
    "Concurrencia": "07 Concurrencia",
    "Telemetria": "07 Concurrencia",
}

METODOS = ("get", "post", "put", "patch", "delete")


def resolver(ref):
    nombre = ref.split("/")[-1]
    return schemas[nombre]


def ejemplo(esquema, vistas=None, opcional=False):
    vistas = vistas or set()
    if not isinstance(esquema, dict):
        return None
    if "$ref" in esquema:
        ref = esquema["$ref"]
        if ref in vistas:
            return {}
        return ejemplo(resolver(ref), vistas | {ref}, opcional)
    if "allOf" in esquema:
        base = {}
        for parte in esquema["allOf"]:
            valor = ejemplo(parte, vistas, opcional)
            if isinstance(valor, dict):
                base.update(valor)
        return base
    if opcional and not any(c in esquema for c in ("example", "default", "enum")):
        # sin valor seguro para lo opcional: null evita fallos de enlace (Guid?, DateTime?),
        # salvo los tipos de valor que no aceptan null en JSON (int, bool, etc.)
        tipo_opcional = esquema.get("type")
        if tipo_opcional in ("integer", "number") and not esquema.get("nullable"):
            return 1
        if tipo_opcional == "boolean" and not esquema.get("nullable"):
            return True
        return None
    if "example" in esquema:
        return esquema["example"]
    if "default" in esquema:
        return esquema["default"]
    if "enum" in esquema and esquema["enum"]:
        return esquema["enum"][0]

    tipo = esquema.get("type")
    if tipo == "object" or "properties" in esquema:
        salida = OrderedDict()
        props = esquema.get("properties", {})
        requeridos = set(esquema.get("required", []))
        for nombre, sub in props.items():
            salida[nombre] = ejemplo(sub, vistas, opcional=(nombre not in requeridos))
        return salida
    if tipo == "array":
        item = ejemplo(esquema.get("items", {}), vistas)
        return [] if item is None else [item]
    if tipo == "integer" or tipo == "number":
        return 1
    if tipo == "boolean":
        return True
    if tipo == "string":
        formato = esquema.get("format")
        if formato == "date-time":
            return "2026-01-01T00:00:00"
        if formato == "date":
            return "2026-01-01"
        return ""
    return None


def esquema_de_param(param):
    return param.get("schema", {"type": "string"})


def test_script(status):
    return [
        "pm.test('Codigo de estado " + str(status) + "', function () {",
        "    pm.response.to.have.status(" + str(status) + ");",
        "});",
    ]


def build():
    carpetas = OrderedDict()
    operaciones = 0

    for ruta, item in doc["paths"].items():
        for metodo in METODOS:
            if metodo not in item:
                continue
            op = item[metodo]
            operaciones += 1

            tags = op.get("tags") or ["General"]
            if metodo == "post" and ruta.endswith("/auth/logout"):
                # logout revoca el JWT: se deja en una carpeta aparte al final de la coleccion
                carpeta = "99 Cierre de sesion (revoca el token)"
            else:
                carpeta = TAG_NOMBRE.get(tags[0], tags[0])

            # --- URL ---
            partes = [seg for seg in ruta.split("/") if seg]
            variables_uso = set()
            por_recurso = {"productos": "producto_id", "categorias": "categoria_id",
                           "marcas": "marca_id", "usuarios": "usuario_id",
                           "movimientos": "movimiento_id"}
            for i, seg in enumerate(partes):
                if seg.startswith("{") and seg.endswith("}"):
                    recurso = partes[i - 1] if i > 0 else ""
                    var = por_recurso.get(recurso, f"{seg[1:-1]}_id")
                    partes[i] = "{{" + var + "}}"
                    variables_uso.add(var)

            consultas = []
            for param in op.get("parameters", []):
                if param.get("in") != "query":
                    continue
                esq = esquema_de_param(param)
                valor = ejemplo(esq)
                consultas.append({
                    "key": param["name"],
                    "value": "" if valor is None else str(valor),
                    "description": param.get("description", ""),
                    "disabled": not param.get("required", False),
                })

            raw = "{{base_url}}/" + "/".join(partes)
            if consultas:
                activas = [f"{c['key']}={c['value']}" for c in consultas if not c.get("disabled")]
                if activas:
                    raw += "?" + "&".join(activas)

            url = OrderedDict()
            url["raw"] = raw
            url["host"] = ["{{base_url}}"]
            url["path"] = partes
            if consultas:
                url["query"] = consultas

            # --- encabezados ---
            encabezados = []
            requiere_auth = bool(op.get("security")) and not (
                metodo == "post" and ruta.endswith("/auth/login"))
            if requiere_auth:
                encabezados.append(OrderedDict([("key", "Authorization"),
                                                ("value", "Bearer {{jwt_token}}")]))

            # --- cuerpo ---
            cuerpo = None
            if metodo in ("post", "put", "patch"):
                contenido = op.get("requestBody", {}).get("content", {})
                medio = ("application/json" if "application/json" in contenido
                         else next(iter(contenido), None))
                if medio:
                    esq = contenido[medio].get("schema", {})
                    if ruta.endswith("/auth/login"):
                        ejemplo_cuerpo = OrderedDict([
                            ("identificador", "{{admin_identificador}}"),
                            ("password", "{{admin_password}}"),
                        ])
                    else:
                        ejemplo_cuerpo = ejemplo(esq)
                    if isinstance(ejemplo_cuerpo, dict) and ejemplo_cuerpo:
                        encabezados.append(OrderedDict([("key", "Content-Type"),
                                                        ("value", "application/json")]))
                        cuerpo = OrderedDict([
                            ("mode", "raw"),
                            ("raw", json.dumps(ejemplo_cuerpo, indent=2, ensure_ascii=False)),
                            ("options", OrderedDict([("raw", OrderedDict([("language", "json")]))])),
                        ])

            # --- respuestas esperadas ---
            esperado = next((c for c in sorted(op.get("responses", {})) if c.startswith("2")), "200")

            descripcion = (op.get("summary") or "").strip()
            if ruta.endswith("/auth/login") and metodo == "post":
                descripcion += ("\n\nCompleta `admin_password` en el entorno "
                                "`Inventario Ingrata` (sale de `BOOTSTRAP_ADMIN_PASSWORD` en "
                                "tu `.env`). En exito el script guarda el JWT en "
                                "`{{jwt_token}}`.")

            solicitud = OrderedDict([
                ("method", metodo.upper()),
                ("header", encabezados),
                ("url", url),
                ("description", descripcion),
            ])
            if cuerpo:
                solicitud["body"] = cuerpo

            eventos = [{"listen": "test",
                        "script": {"exec": test_script(esperado), "type": "text/javascript"}}]
            if ruta.endswith("/auth/login") and metodo == "post":
                eventos[0]["script"]["exec"] += [
                    "",
                    "if (pm.response.code === 200) {",
                    "    pm.collectionVariables.set('jwt_token', pm.response.json().token);",
                    "    console.log('Token guardado en la variable de coleccion jwt_token');",
                    "}",
                ]

            peticion = OrderedDict([
                ("name", f"{metodo.upper()} /{'/'.join(partes)}"),
                ("request", solicitud),
                ("event", eventos),
            ])

            carpetas.setdefault(carpeta, []).append(peticion)

    coleccion = OrderedDict([
        ("info", OrderedDict([
            ("_postman_id", str(uuid.uuid5(uuid.NAMESPACE_URL, "ingrata-postman"))),
            ("name", "Inventario Ingrata — API"),
            ("description",
             "Colección generada desde `docs/openapi.json` (OpenAPI 3.0).\n\n"
             "1. Importa el entorno `docs/postman/InventarioIngrata.postman_environment.json` "
             "y selecciónalo; ajusta `base_url` si la API corre en otro host/puerto "
             "(por defecto `http://localhost:8090`).\n"
             "2. Completa `admin_password` en el entorno (sale de `BOOTSTRAP_ADMIN_PASSWORD` "
             "en tu `.env`).\n"
             "3. Ejecuta `POST /api/auth/login` primero: la prueba del script guarda el JWT "
             "en la variable de colección `jwt_token` y las demás peticiones lo envían en "
             "`Authorization: Bearer {{jwt_token}}`.\n"
             "4. `99 Cierre de sesion` va al final: `logout` revoca el JWT y las peticiones "
             "posteriores quedarian sin sesion.\n\n"
             "Requiere el stack levantado (`docker compose up -d`). Las peticiones de "
             "escritura traen marcadores vacios en los campos obligatorios (`\"\"`): "
             "completalos antes de enviar; los identificadores de ruta y los filtros salen "
             "de las variables de la coleccion (`producto_id`, `categoria_id`, ...)."),
            ("schema", "https://schema.getpostman.com/json/collection/v2.1.0/collection.json"),
        ])),
        ("item", [OrderedDict([("name", nombre), ("item", items)])
                  for nombre, items in sorted(carpetas.items())]),
        ("variable", [
            {"key": "base_url", "value": "http://localhost:8090", "type": "string"},
            {"key": "jwt_token", "value": "", "type": "string"},
            {"key": "producto_id", "value": "1", "type": "string"},
            {"key": "categoria_id", "value": "1", "type": "string"},
            {"key": "marca_id", "value": "1", "type": "string"},
            {"key": "usuario_id", "value": "1", "type": "string"},
            {"key": "movimiento_id", "value": "1", "type": "string"},
        ]),
    ])

    entorno = OrderedDict([
        ("id", str(uuid.uuid5(uuid.NAMESPACE_URL, "ingrata-entorno"))),
        ("name", "Inventario Ingrata"),
        ("values", [
            {"key": "base_url", "value": "http://localhost:8090", "type": "default",
             "enabled": True},
            {"key": "admin_identificador", "value": "admin", "type": "default", "enabled": True},
            {"key": "admin_password", "value": "", "type": "secret", "enabled": True},
        ]),
        ("_postman_variable_scope", "environment"),
    ])

    os.makedirs(OUT_DIR, exist_ok=True)
    json.dump(coleccion, open(COLL_PATH, "w", encoding="utf-8"),
              indent=2, ensure_ascii=False)
    json.dump(entorno, open(ENV_PATH, "w", encoding="utf-8"),
              indent=2, ensure_ascii=False)
    print(f"operaciones: {operaciones}")
    print(f"carpetas: {list(carpetas)}")
    print("peticiones:", sum(len(v) for v in carpetas.values()))
    print("->", COLL_PATH)
    print("->", ENV_PATH)


build()
