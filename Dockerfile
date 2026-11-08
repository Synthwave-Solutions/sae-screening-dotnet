# One image, two services. SERVICE=coordinator (default) or SERVICE=connectors.
# The connectors image gets QGIS added once the PyQGIS runner is built (week of 17 November).
FROM python:3.12-slim
COPY --from=ghcr.io/astral-sh/uv:0.5 /uv /usr/local/bin/uv
WORKDIR /app
COPY pyproject.toml uv.lock* ./
RUN uv sync --no-dev --frozen --no-install-project || uv sync --no-dev --no-install-project
COPY coordinator ./coordinator
COPY connectors ./connectors
COPY specialists ./specialists
COPY config ./config
COPY scripts ./scripts
RUN uv sync --no-dev --frozen
ENV SERVICE=coordinator PORT=8000
EXPOSE 8000
CMD ["sh", "-c", "/app/.venv/bin/uvicorn ${SERVICE}.app:app --host 0.0.0.0 --port ${PORT}"]
