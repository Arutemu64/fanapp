from pathlib import Path
from tempfile import NamedTemporaryFile

from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric import ec
from webpush.vapid import VAPID

from fanfan.common.paths import SECRETS_DIR

PRIVATE_KEY_NAME = "private_key.pem"
PUBLIC_KEY_NAME = "public_key.pem"


def generate_vapid_keys() -> tuple[bytes, bytes, str]:
    """Generate a VAPID keypair.

    Returns (private_key_pem, public_key_pem, application_server_key). The third
    value is the base64url-encoded (unpadded) public key the frontend uses to
    subscribe to Web Push. This is the single import site for the webpush API,
    so a future webpush change only touches this module.
    """
    return VAPID.generate_keys()


def derive_public_key(private: Path) -> tuple[bytes, str]:
    key = serialization.load_pem_private_key(private.read_bytes(), password=None)
    if not isinstance(key, ec.EllipticCurvePrivateKey) or not isinstance(
        key.curve, ec.SECP256R1
    ):
        msg = "Expected a P-256 VAPID private key"
        raise TypeError(msg)
    public = key.public_key()
    pem = public.public_bytes(
        serialization.Encoding.PEM, serialization.PublicFormat.SubjectPublicKeyInfo
    )
    return pem, VAPID.get_application_server_key(public)


def verify_public_key(public: Path, expected: str) -> None:
    key = serialization.load_pem_public_key(public.read_bytes())
    if (
        not isinstance(key, ec.EllipticCurvePublicKey)
        or VAPID.get_application_server_key(key) != expected
    ):
        msg = "VAPID public and private keys disagree"
        raise ValueError(msg)


def _create_file(path: Path, data: bytes) -> None:
    # Exclusive publication also protects against two concurrent bootstrap runs.
    with NamedTemporaryFile(dir=path.parent, delete_on_close=False) as tmp:
        tmp.write(data)
        tmp.close()
        path.hardlink_to(tmp.name)


def prepare_vapid_keys(directory: Path, *, allow_new: bool) -> str:
    private = directory / PRIVATE_KEY_NAME
    public = directory / PUBLIC_KEY_NAME
    if private.exists():
        pem, key = derive_public_key(private)
    elif public.exists() or not allow_new:
        msg = "Restore the missing VAPID private key from backup"
        raise ValueError(msg)
    else:
        return write_vapid_keys(directory)

    if public.exists():
        verify_public_key(public, key)
    else:
        _create_file(public, pem)
    private.chmod(0o600)
    return key


def write_vapid_keys(secrets_dir: Path) -> str:
    """Create a new key pair without replacing an existing identity."""
    public = secrets_dir / PUBLIC_KEY_NAME
    if public.exists():
        msg = (
            "VAPID public key already exists. Restore its private key or run bootstrap."
        )
        raise FileExistsError(msg)
    private_pem, public_pem, application_server_key = generate_vapid_keys()
    secrets_dir.mkdir(mode=0o700, parents=True, exist_ok=True)
    _create_file(secrets_dir / PRIVATE_KEY_NAME, private_pem)
    _create_file(public, public_pem)
    return application_server_key


def main() -> None:
    try:
        application_server_key = write_vapid_keys(SECRETS_DIR)
    except FileExistsError as exc:
        raise SystemExit(str(exc)) from None
    print(f"keys written to {SECRETS_DIR}")
    print(f"application_server_key={application_server_key}")


if __name__ == "__main__":
    main()
