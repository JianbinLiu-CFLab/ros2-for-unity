# syntax=docker/dockerfile:1.4
## Modifications Copyright (c) 2026 Jianbin Liu.
##
## Modifications by Jianbin Liu:
## - Defaulted the container toolchain to Jazzy/.NET 10 to match ros2cs tests.
## - Removed stale apt caches after package installs to keep the image smaller.
## - Added CI-candidate command helpers and reduced broad filesystem permissions.
## - Installed Ninja because the R2FU build scripts explicitly select that generator.
## - Installed the tf2 benchmark CMake dependency required by source builds with tests.
## - Selected the Fast DDS package name and the .NET 10 install path per distro for Humble/Jazzy/Lyrical images.
## - Installed rmw_zenoh_cpp in Lyrical images for the standalone zenoh runtime closure.
## - Installed the ROS-independent native closure check used by the CI smoke.
## - Replaced the unverified dotnet-install script fallback with a pinned SDK archive checked against a SHA-512.

ARG ROS2_DISTRO=jazzy
FROM ros:${ROS2_DISTRO}-ros-base
# .NET 10 matches the current ros2cs test target; core/common remain netstandard2.0 for Unity compatibility.
ARG DOTNET_SDK_PACKAGE=dotnet-sdk-10.0
# Fallback SDK archive; the hash is the linux-x64 tar.gz entry of the official .NET 10.0 release metadata.
ARG DOTNET_SDK_VERSION=10.0.116
ARG DOTNET_SDK_SHA512=8b338a75393d4e3d1b0fbd9030dacfe6a4c6701c923f9734b92e8716bd44ca95dcf8c0e9278a4950b4295d51d2d1ce09009e9fbfdc5cbb3236f1e2a76b8f4e12
SHELL ["/bin/bash", "-o", "pipefail", "-c"]

ENV DEBIAN_FRONTEND=noninteractive
ENV R2FU_WORKDIR=/workdir/ros2-for-unity
ENV NUGET_PACKAGES=/workdir/cache/nuget

# Fast DDS ships as ros-<distro>-fastrtps up to Jazzy and as ros-<distro>-fastdds from Kilted on.
# Ubuntu archives without the .NET 10 SDK package (Humble/22.04) install the pinned SDK archive instead and
# fail before extracting it unless its SHA-512 matches;
# libicu-dev pulls the ICU runtime that the dotnet host needs on every Ubuntu release.
# Lyrical standalone builds also collect rmw_zenoh_cpp and the zenoh-c runtime, so its image installs them.
# python3-vcstool comes from the ROS apt repository, which every ros:<distro> image already configures.
RUN --mount=type=cache,target=/var/cache/apt,sharing=locked \
    --mount=type=cache,target=/var/lib/apt,sharing=locked \
    rm -f /etc/apt/apt.conf.d/docker-clean \
    && apt-get update \
    && if apt-cache show "ros-${ROS_DISTRO}-fastdds" >/dev/null 2>&1; then \
         fastdds_package="ros-${ROS_DISTRO}-fastdds"; \
       else \
         fastdds_package="ros-${ROS_DISTRO}-fastrtps"; \
       fi \
    && zenoh_package="" \
    && if [ "${ROS_DISTRO}" = "lyrical" ]; then \
         zenoh_package="ros-${ROS_DISTRO}-rmw-zenoh-cpp"; \
       fi \
    && if apt-cache show "${DOTNET_SDK_PACKAGE}" >/dev/null 2>&1; then \
         dotnet_package="${DOTNET_SDK_PACKAGE}"; \
       else \
         dotnet_package=""; \
       fi \
    && apt-get install -y --no-install-recommends \
    ca-certificates \
    curl \
    git \
    libicu-dev \
    ninja-build \
    patchelf \
    python3-vcstool \
    rsync \
    ${dotnet_package} \
    ros-${ROS_DISTRO}-ament-cmake-google-benchmark \
    ros-${ROS_DISTRO}-test-msgs \
    ${fastdds_package} \
    ${zenoh_package} \
    ros-${ROS_DISTRO}-rmw-fastrtps-cpp \
    ros-${ROS_DISTRO}-cyclonedds \
    ros-${ROS_DISTRO}-rmw-cyclonedds-cpp \
    && if [ -z "${dotnet_package}" ]; then \
         { [ "$(dpkg --print-architecture)" = "amd64" ] || { echo "The pinned .NET SDK archive is linux-x64 only." >&2; false; }; } \
         && curl -fsSL "https://builds.dotnet.microsoft.com/dotnet/Sdk/${DOTNET_SDK_VERSION}/dotnet-sdk-${DOTNET_SDK_VERSION}-linux-x64.tar.gz" -o /tmp/dotnet-sdk.tar.gz \
         && echo "${DOTNET_SDK_SHA512}  /tmp/dotnet-sdk.tar.gz" | sha512sum -c - \
         && mkdir -p /usr/share/dotnet \
         && tar -xzf /tmp/dotnet-sdk.tar.gz -C /usr/share/dotnet \
         && ln -sf /usr/share/dotnet/dotnet /usr/bin/dotnet \
         && rm -f /tmp/dotnet-sdk.tar.gz; \
       fi \
    && dotnet --version

COPY entrypoint.sh /entrypoint.sh
COPY ci_smoke.sh /usr/local/bin/r2fu-ci-smoke
COPY check_native_closure.sh /usr/local/bin/r2fu-check-native-closure
RUN chmod +x /entrypoint.sh /usr/local/bin/r2fu-ci-smoke /usr/local/bin/r2fu-check-native-closure

# /workdir must be writable for arbitrary host uid/gid mappings used by run_container.sh.
# Use a sticky world-writable work root instead of recursively chmodding /home.
RUN mkdir -p /workdir/ros2-for-unity /workdir/cache/nuget /workdir/custom_messages \
    && chmod 1777 /workdir /workdir/ros2-for-unity /workdir/cache /workdir/cache/nuget /workdir/custom_messages

ENTRYPOINT [ "/entrypoint.sh" ]
