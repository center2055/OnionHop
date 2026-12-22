# Pins the version string, so the build never calls git or cat (Windows).
REV_ID := 2.21.0-onionhop
include $(call all-subdir-makefiles)
