"""Pack DB-IP Lite CSV ranges into the offline desktop and Android tables."""

import argparse
import csv
import gzip
import ipaddress
import struct
from pathlib import Path


class CountryTable:
    def __init__(self, width: int):
        self.width = width
        self.starts = bytearray()
        self.codes = bytearray()
        self.next_address = 0
        self.country = "ZZ"

    def _transition(self, address: int, country: str) -> None:
        if country != self.country:
            self.starts.extend(address.to_bytes(self.width, "big"))
            self.codes.extend(country.encode("ascii"))
            self.country = country

    def add(self, first: int, final: int, code: str) -> None:
        if first > final or first < self.next_address:
            raise ValueError("Country ranges must be sorted and disjoint")
        if len(code) != 2 or any(not "A" <= letter <= "Z" for letter in code):
            raise ValueError("Invalid ASCII country code")
        if first > self.next_address:
            self._transition(self.next_address, "ZZ")
        self._transition(first, code)
        self.next_address = final + 1

    def write(self, path: Path) -> None:
        # Mark any gap after the final range, unless it ends at the last address.
        width, starts, codes = self.width, self.starts, self.codes
        if self.next_address < 1 << (8 * width):
            self._transition(self.next_address, "ZZ")

        # Each /16 bucket gives the half-open slice of starts with that prefix.
        # The prefix replaces two bytes in every row. Keeping each suffix byte in
        # its own column groups long runs of equal octets for gzip.
        count = len(codes) // 2
        offsets = bytearray()
        index = 0
        for prefix in range(65537):
            while index < count and struct.unpack_from(">H", starts, index * width)[0] < prefix:
                index += 1
            offsets.extend(struct.pack("<I", index))

        with path.open("wb") as output, gzip.GzipFile(
            filename="", mode="wb", fileobj=output, mtime=0, compresslevel=9
        ) as table:
            table.write(struct.pack("<3sBI", b"IP2", width, count))
            table.write(offsets)
            for column in range(2, width):
                table.write(starts[column::width])
            table.write(codes)


def pack(source: Path, output: Path) -> None:
    output.mkdir(parents=True, exist_ok=True)
    families = {4: CountryTable(4), 6: CountryTable(16)}
    with gzip.open(source, "rt", encoding="utf-8", newline="") as data:
        for first, final, code in csv.reader(data):
            lo, hi = ipaddress.ip_address(first), ipaddress.ip_address(final)
            if lo.version != hi.version:
                raise ValueError("Mixed address families in country range")
            families[lo.version].add(int(lo), int(hi), code)
    for version, table in families.items():
        table.write(output / f"ipv{version}.ranges.gz")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    pack(args.source, args.output)
