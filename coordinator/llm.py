"""Claude through Microsoft Foundry, inside Solar Africa's own Azure tenant (CK-D17).

Managed identity in Azure (azure_ad_token_provider); an API key only for local runs.
The model is configuration: the technical plan names Claude Sonnet 5.5.

Three calls cover every agent:
- `complete`: text back (plan wording, reasons).
- `parse`: a validated Pydantic object back (structured outputs).
- `research`: the server-side web search tool, basic version (the one Foundry hosted on Azure offers).
"""
from functools import lru_cache

from anthropic import AnthropicFoundry
from pydantic import BaseModel

from coordinator.config import get_settings

# Foundry hosted on Azure offers the basic web search version only.
WEB_SEARCH_TOOL = "web_search_20250305"


class RefusalError(RuntimeError):
    pass


@lru_cache
def get_client() -> AnthropicFoundry:
    s = get_settings()
    if s.foundry_api_key:
        return AnthropicFoundry(resource=s.foundry_resource, api_key=s.foundry_api_key)
    from azure.identity import DefaultAzureCredential, get_bearer_token_provider

    provider = get_bearer_token_provider(DefaultAzureCredential(), s.foundry_token_scope)
    return AnthropicFoundry(resource=s.foundry_resource, azure_ad_token_provider=provider)


def _openai():
    """Fallback provider: Azure OpenAI in the same tenant, chosen with LLM_PROVIDER=azure_openai."""
    from openai import AzureOpenAI

    s = get_settings()
    if s.azure_openai_api_key:
        return AzureOpenAI(azure_endpoint=s.azure_openai_endpoint, api_key=s.azure_openai_api_key,
                           api_version=s.azure_openai_api_version)
    from azure.identity import DefaultAzureCredential, get_bearer_token_provider

    provider = get_bearer_token_provider(DefaultAzureCredential(), "https://cognitiveservices.azure.com/.default")
    return AzureOpenAI(azure_endpoint=s.azure_openai_endpoint, azure_ad_token_provider=provider,
                       api_version=s.azure_openai_api_version)


def _is_openai() -> bool:
    return get_settings().llm_provider == "azure_openai"


def is_configured() -> bool:
    s = get_settings()
    return bool(s.azure_openai_endpoint and s.azure_openai_deployment) if _is_openai() else bool(s.foundry_resource)


def supports_research() -> bool:
    return is_configured() and not _is_openai()


def _check(response) -> None:
    if response.stop_reason == "refusal":
        raise RefusalError(f"model declined: {getattr(response, 'stop_details', None)}")


def _text(response) -> str:
    return "".join(block.text for block in response.content if block.type == "text")


def complete(system: str, user: str, max_tokens: int = 16000) -> str:
    """One call, text back. Thinking stays adaptive (the model default); effort is configuration."""
    s = get_settings()
    if _is_openai():
        r = _openai().chat.completions.create(
            model=s.azure_openai_deployment, max_completion_tokens=max_tokens,
            messages=[{"role": "system", "content": system}, {"role": "user", "content": user}])
        return r.choices[0].message.content or ""
    response = get_client().messages.create(
        model=s.foundry_model,
        max_tokens=max_tokens,
        system=system,
        output_config={"effort": s.foundry_effort},
        messages=[{"role": "user", "content": user}],
    )
    _check(response)
    return _text(response)


def parse[T: BaseModel](system: str, user: str, output: type[T], max_tokens: int = 16000) -> T:
    """One call, a validated object back (structured outputs)."""
    s = get_settings()
    if _is_openai():
        r = _openai().chat.completions.create(
            model=s.azure_openai_deployment, max_completion_tokens=max_tokens,
            messages=[{"role": "system", "content": system}, {"role": "user", "content": user}],
            response_format={"type": "json_schema", "json_schema": {
                "name": output.__name__.strip("_") or "output", "schema": output.model_json_schema()}})
        return output.model_validate_json(r.choices[0].message.content or "{}")
    response = get_client().messages.parse(
        model=s.foundry_model,
        max_tokens=max_tokens,
        system=system,
        output_config={"effort": s.foundry_effort},
        output_format=output,
        messages=[{"role": "user", "content": user}],
    )
    _check(response)
    return response.parsed_output


def research(system: str, user: str, max_uses: int = 8, max_tokens: int = 16000) -> tuple[str, list[dict]]:
    """Web research with the server-side search tool. Returns the final text and the sources it searched.

    Server tools can pause a long turn (stop_reason "pause_turn"): send the turn back and the server continues.
    """
    s = get_settings()
    if _is_openai():
        return "", []  # no web search on the fallback provider: online research is off
    tools = [{"type": WEB_SEARCH_TOOL, "name": "web_search", "max_uses": max_uses}]
    messages: list[dict] = [{"role": "user", "content": user}]
    sources: list[dict] = []
    for _ in range(5):
        response = get_client().messages.create(
            model=s.foundry_model, max_tokens=max_tokens, system=system, tools=tools,
            output_config={"effort": s.foundry_effort}, messages=messages,
        )
        _check(response)
        for block in response.content:
            if block.type == "web_search_tool_result" and isinstance(block.content, list):
                sources += [{"url": r.url, "title": r.title} for r in block.content if hasattr(r, "url")]
        if response.stop_reason != "pause_turn":
            return _text(response), sources
        messages.append({"role": "assistant", "content": response.content})
    return _text(response), sources


def run_tools(system: str, user: str, tools: list, max_turns: int = 12, max_tokens: int = 16000) -> tuple[str, list[dict]]:
    """An agent loop with client tools (coordinator.tools.Tool): the model calls them, we run them, until it
    answers. Works for both providers. Returns the final text and a log of every call (name, input, output)."""
    s = get_settings()
    by_name = {t.name: t for t in tools}
    log: list[dict] = []

    def run(name: str, args: dict) -> str:
        tool = by_name.get(name)
        out = tool.call(args) if tool else f"unknown tool {name}"
        log.append({"tool": name, "input": args, "output": out[:4000]})
        return out

    if _is_openai():
        import json

        client = _openai()
        spec = [{"type": "function", "function": {"name": t.name, "description": t.description, "parameters": t.schema}}
                for t in tools]
        messages: list[dict] = [{"role": "system", "content": system}, {"role": "user", "content": user}]
        for _ in range(max_turns):
            msg = client.chat.completions.create(model=s.azure_openai_deployment, max_completion_tokens=max_tokens,
                                                 messages=messages, tools=spec).choices[0].message
            if not msg.tool_calls:
                return msg.content or "", log
            messages.append({"role": "assistant", "content": msg.content or "", "tool_calls": [
                {"id": c.id, "type": "function", "function": {"name": c.function.name, "arguments": c.function.arguments}}
                for c in msg.tool_calls]})
            for c in msg.tool_calls:
                try:
                    args = json.loads(c.function.arguments or "{}")
                except ValueError:
                    args = {}
                messages.append({"role": "tool", "tool_call_id": c.id, "content": run(c.function.name, args)})
        return "", log

    spec = [{"name": t.name, "description": t.description, "input_schema": t.schema} for t in tools]
    messages = [{"role": "user", "content": user}]
    for _ in range(max_turns):
        response = get_client().messages.create(model=s.foundry_model, max_tokens=max_tokens, system=system,
                                                tools=spec, output_config={"effort": s.foundry_effort}, messages=messages)
        _check(response)
        if response.stop_reason == "pause_turn":
            messages.append({"role": "assistant", "content": response.content})
            continue
        calls = [b for b in response.content if b.type == "tool_use"]
        if response.stop_reason != "tool_use" or not calls:
            return _text(response), log
        messages.append({"role": "assistant", "content": response.content})
        messages.append({"role": "user", "content": [
            {"type": "tool_result", "tool_use_id": b.id, "content": run(b.name, dict(b.input))} for b in calls]})
    return "", log
