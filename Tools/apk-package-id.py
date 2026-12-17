#!/usr/bin/env python3
# AgOpenWeb
# Copyright (C) 2024-2026 AgOpenWeb Contributors
# SPDX-License-Identifier: Apache-2.0
"""Print the package name (the Android application ID) an APK installs as.

Reads the `package` attribute of the `<manifest>` element from the APK's
AndroidManifest.xml, which is Android's compiled (binary) XML, so the whole name
is compared and never a piece of it: `com.agopenweb.android.fork.debug` is not
`com.agopenweb.android.fork`. Fork only (renatorgr/AgOpenWeb): the build workflows
check that the fork's APK is its own app.

Usage:
  Tools/apk-package-id.py <file.apk>   prints the package name

Exits 1, with the reason on stderr, when the manifest can't be read.
"""
import struct
import sys
import zipfile

RES_STRING_POOL_TYPE = 0x0001
RES_XML_TYPE = 0x0003
RES_XML_START_ELEMENT_TYPE = 0x0102
UTF8_FLAG = 0x100
TYPE_STRING = 0x03
NO_ENTRY = 0xFFFFFFFF


def _utf8_length(data, p):
    """A string pool length in UTF-8 form: one byte, or two with the high bit set."""
    n = data[p]
    if n & 0x80:
        return ((n & 0x7F) << 8) | data[p + 1], p + 2
    return n, p + 1


def _strings(data, at):
    """The strings of the string pool chunk at `at`."""
    _, header_size, _, count, _, flags, strings_start, _ = struct.unpack_from("<HHIIIIII", data, at)
    offsets = struct.unpack_from(f"<{count}I", data, at + header_size)
    base = at + strings_start
    out = []
    for offset in offsets:
        p = base + offset
        if flags & UTF8_FLAG:
            _, p = _utf8_length(data, p)        # its length in characters
            n, p = _utf8_length(data, p)        # its length in bytes
            out.append(data[p:p + n].decode("utf-8"))
        else:
            n = struct.unpack_from("<H", data, p)[0]
            p += 2
            if n & 0x8000:
                n = ((n & 0x7FFF) << 16) | struct.unpack_from("<H", data, p)[0]
                p += 2
            out.append(data[p:p + 2 * n].decode("utf-16-le"))
    return out


def package_of(manifest):
    """The `package` attribute of the first element, which must be `<manifest>`."""
    kind, header_size, _ = struct.unpack_from("<HHI", manifest, 0)
    if kind != RES_XML_TYPE:
        raise ValueError("AndroidManifest.xml is not Android's binary XML")
    strings = None
    at = header_size
    while at + 8 <= len(manifest):
        kind, chunk_header, chunk_size = struct.unpack_from("<HHI", manifest, at)
        if chunk_size < 8:
            raise ValueError(f"a chunk of {chunk_size} bytes at {at}")
        if kind == RES_STRING_POOL_TYPE and strings is None:
            strings = _strings(manifest, at)
        elif kind == RES_XML_START_ELEMENT_TYPE:
            if strings is None:
                raise ValueError("an element before the string pool")
            ext = at + chunk_header
            _, name, attr_start, attr_size, attr_count = struct.unpack_from("<IIHHH", manifest, ext)
            if strings[name] != "manifest":
                raise ValueError(f"the first element is <{strings[name]}>, not <manifest>")
            for i in range(attr_count):
                ns, attr_name, raw, _, _, data_type, data = struct.unpack_from(
                    "<IIIHBBI", manifest, ext + attr_start + i * attr_size)
                if ns != NO_ENTRY or strings[attr_name] != "package":
                    continue
                if raw != NO_ENTRY:
                    return strings[raw]
                if data_type == TYPE_STRING:
                    return strings[data]
                raise ValueError("the package attribute is not a string")
            raise ValueError("<manifest> has no package attribute")
        at += chunk_size
    raise ValueError("no <manifest> element")


def main(argv):
    if len(argv) != 2:
        print(__doc__, file=sys.stderr)
        return 2
    try:
        with zipfile.ZipFile(argv[1]) as apk:
            print(package_of(apk.read("AndroidManifest.xml")))
    except (OSError, KeyError, ValueError, IndexError, struct.error, zipfile.BadZipFile, UnicodeDecodeError) as e:
        print(f"{argv[1]}: can't read the package name: {e}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
