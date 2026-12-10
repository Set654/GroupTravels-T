"""Ошибки на границах приложения; сообщения провайдеров наружу не передаются."""


class ConfigurationError(RuntimeError):
    pass


class ProviderError(RuntimeError):
    pass


class ProviderTimeoutError(ProviderError):
    pass


class ProviderUnavailableError(ProviderError):
    pass


class ServiceBusyError(RuntimeError):
    pass


class UnsupportedPlaceUrl(ValueError):
    pass


class PlaceNotFoundError(ValueError):
    pass


class PlaceNotImportableError(ValueError):
    pass
