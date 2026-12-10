"""HTTP DTO v1: camelCase для C#, snake_case внутри Python."""

import re
from typing import Annotated, Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator
from pydantic.alias_generators import to_camel

Category = Literal["sights", "museums", "parks", "culture", "entertainment"]
SortOrder = Literal["distance", "name", "provider"]
Latitude = Annotated[float, Field(ge=-90, le=90, allow_inf_nan=False)]
Longitude = Annotated[float, Field(ge=-180, le=180, allow_inf_nan=False)]


class Model(BaseModel):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True,
                              extra="forbid", allow_inf_nan=False)


class CityLookup(Model):
    query: str = Field(min_length=1, max_length=200)
    country_code: str | None = Field(default=None, pattern=r"^[a-z]{2}$")

    @field_validator("query", "country_code", mode="before")
    @classmethod
    def clean_text(cls, value):
        if value is None:
            return None
        if not isinstance(value, str) or any(ord(c) < 32 or ord(c) == 127 for c in value):
            raise ValueError("Ожидался текст без управляющих символов.")
        return value.strip()

    @field_validator("country_code", mode="before")
    @classmethod
    def lower_country(cls, value):
        return value.strip().lower() if isinstance(value, str) else value


class SearchQuery(Model):
    city: str = Field(min_length=1, max_length=200)
    country_code: str | None = Field(default=None, pattern=r"^[a-z]{2}$")
    city_id: str | None = Field(default=None, pattern=r"^[A-Za-z0-9._~-]{2,2048}$")
    category: Category = "sights"
    limit: int = Field(default=20, ge=1, le=20)
    sort: SortOrder = "distance"

    @field_validator("city", "country_code", mode="before")
    @classmethod
    def clean_text(cls, value):
        return CityLookup.clean_text(value)

    @field_validator("country_code", mode="before")
    @classmethod
    def lower_country(cls, value):
        return CityLookup.lower_country(value)

    @field_validator("limit", mode="before")
    @classmethod
    def integer_limit(cls, value):
        if isinstance(value, bool) or (isinstance(value, str) and not re.fullmatch(r"[0-9]{1,2}", value)):
            raise ValueError("limit должен быть целым числом.")
        return value


class ImportRequest(Model):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=False, extra="forbid")
    source_url: str = Field(min_length=1, max_length=2048, strict=True)


class ResponseModel(Model):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True,
                              extra="forbid", strict=True, allow_inf_nan=False)


class City(ResponseModel):
    source_id: str = Field(min_length=2, max_length=2048, pattern=r"^[A-Za-z0-9._~-]+$")
    name: str = Field(min_length=1)
    country: str | None
    country_code: str = Field(pattern=r"^[a-z]{2}$")
    state: str | None
    display_name: str = Field(min_length=1)
    latitude: Latitude
    longitude: Longitude
    confidence: Annotated[float, Field(ge=0, le=1)] | None


class Place(ResponseModel):
    source: Literal["Geoapify", "Wikipedia"]
    source_id: str | None
    name: str | None
    address: str | None
    latitude: Latitude
    longitude: Longitude
    categories: list[str]
    distance_meters: Annotated[float, Field(ge=0)] | None
    description: Annotated[str, Field(max_length=500)] | None
    source_url: str | None


class Attribution(ResponseModel):
    name: str
    url: str


class CityResponse(ResponseModel):
    source: Literal["Geoapify"]
    cities: list[City]
    attributions: list[Attribution]


class SearchResponse(ResponseModel):
    source: Literal["Geoapify"]
    city: City
    places: list[Place]
    attributions: list[Attribution]


class ImportResponse(ResponseModel):
    place: Place
    attributions: list[Attribution]


class CategoryItem(ResponseModel):
    code: Category
    name: str


class CategoryResponse(ResponseModel):
    categories: list[CategoryItem]


class ErrorResponse(ResponseModel):
    code: str
    message: str
    candidates: list[City]


class HealthResponse(ResponseModel):
    status: Literal["ok"] = "ok"
