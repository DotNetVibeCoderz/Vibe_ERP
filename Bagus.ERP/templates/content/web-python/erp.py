import os

from bagus_erp import BagusClient


def setting(name: str) -> str:
    value = os.environ.get(name)
    if not value:
        raise SystemExit(f"Set {name}.")
    return value


erp = BagusClient(setting("BAGUS_URL"), client_id=setting("BAGUS_CLIENT_ID"), client_secret=setting("BAGUS_CLIENT_SECRET"))
