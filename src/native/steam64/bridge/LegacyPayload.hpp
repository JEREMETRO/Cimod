#pragma once
#include "string.h"
namespace SteamAPIWrap {
template <typename Native> struct LegacyPayload;
template <> struct LegacyPayload<DlcInstalled_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const DlcInstalled_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nAppID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RegisterActivationCodeResponse_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const RegisterActivationCodeResponse_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unPackageRegistered);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<AppProofOfPurchaseKeyResponse_t> {
  enum { Size = 72 };
  unsigned char data[72];
  explicit LegacyPayload(const AppProofOfPurchaseKeyResponse_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchKey) >= 64, "legacy string bound");
    memcpy(data + 8, source.m_rgchKey, 64);
  }
};
template <> struct LegacyPayload<RemoteStorageFileShareResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const RemoteStorageFileShareResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hFile);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageDownloadUGCResult_t> {
  enum { Size = 296 };
  unsigned char data[296];
  explicit LegacyPayload(const RemoteStorageDownloadUGCResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hFile);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nSizeInBytes);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
    static_assert(sizeof(source.m_pchFileName) >= 260, "legacy string bound");
    memcpy(data + 24, source.m_pchFileName, 260);
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDOwner);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 288, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStoragePublishFileResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const RemoteStoragePublishFileResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageUpdatePublishedFileResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const RemoteStorageUpdatePublishedFileResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageGetPublishedFileDetailsResult_t> {
  enum { Size = 9752 };
  unsigned char data[9752];
  explicit LegacyPayload(const RemoteStorageGetPublishedFileDetailsResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nCreatorAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nConsumerAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchTitle) >= 129, "legacy string bound");
    memcpy(data + 24, source.m_rgchTitle, 129);
    static_assert(sizeof(source.m_rgchDescription) >= 8000, "legacy string bound");
    memcpy(data + 153, source.m_rgchDescription, 8000);
    { unsigned long long value = static_cast<unsigned long long>(source.m_hFile);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8160, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hPreviewFile);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8168, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDOwner);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8176, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_rtimeCreated);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8184, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_rtimeUpdated);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8188, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eVisibility);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8192, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bBanned);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 8196, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchTags) >= 1025, "legacy string bound");
    memcpy(data + 8197, source.m_rgchTags, 1025);
    { unsigned char value = static_cast<unsigned char>(source.m_bTagsTruncated);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 9222, &value, sizeof(value)); }
    static_assert(sizeof(source.m_pchFileName) >= 260, "legacy string bound");
    memcpy(data + 9223, source.m_pchFileName, 260);
    { int value = static_cast<int>(source.m_nFileSize);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 9484, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nPreviewFileSize);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 9488, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchURL) >= 256, "legacy string bound");
    memcpy(data + 9492, source.m_rgchURL, 256);
  }
};
template <> struct LegacyPayload<RemoteStorageDeletePublishedFileResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const RemoteStorageDeletePublishedFileResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageEnumerateUserPublishedFilesResult_t> {
  enum { Size = 416 };
  unsigned char data[416];
  explicit LegacyPayload(const RemoteStorageEnumerateUserPublishedFilesResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgPublishedFileId) / sizeof(source.m_rgPublishedFileId[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgPublishedFileId[i]);
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 16 + i * 8, &value, sizeof(value));
    }
  }
};
template <> struct LegacyPayload<RemoteStorageSubscribePublishedFileResult_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const RemoteStorageSubscribePublishedFileResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageEnumerateUserSubscribedFilesResult_t> {
  enum { Size = 616 };
  unsigned char data[616];
  explicit LegacyPayload(const RemoteStorageEnumerateUserSubscribedFilesResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgPublishedFileId) / sizeof(source.m_rgPublishedFileId[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgPublishedFileId[i]);
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 16 + i * 8, &value, sizeof(value));
    }
    static_assert(sizeof(source.m_rgRTimeSubscribed) / sizeof(source.m_rgRTimeSubscribed[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned int value = static_cast<unsigned int>(source.m_rgRTimeSubscribed[i]);
      static_assert(sizeof(value) == 4, "legacy array element width");
      memcpy(data + 416 + i * 4, &value, sizeof(value));
    }
  }
};
template <> struct LegacyPayload<RemoteStorageUnsubscribePublishedFileResult_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const RemoteStorageUnsubscribePublishedFileResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageGetPublishedItemVoteDetailsResult_t> {
  enum { Size = 32 };
  unsigned char data[32];
  explicit LegacyPayload(const RemoteStorageGetPublishedItemVoteDetailsResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_unPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nVotesFor);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nVotesAgainst);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nReports);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 24, &value, sizeof(value)); }
    { float value = static_cast<float>(source.m_fScore);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 28, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageUpdateUserPublishedItemVoteResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const RemoteStorageUpdateUserPublishedItemVoteResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageUserVoteDetails_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const RemoteStorageUserVoteDetails_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eVote);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageEnumerateUserSharedWorkshopFilesResult_t> {
  enum { Size = 416 };
  unsigned char data[416];
  explicit LegacyPayload(const RemoteStorageEnumerateUserSharedWorkshopFilesResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgPublishedFileId) / sizeof(source.m_rgPublishedFileId[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgPublishedFileId[i]);
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 16 + i * 8, &value, sizeof(value));
    }
  }
};
template <> struct LegacyPayload<RemoteStorageSetUserPublishedFileActionResult_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const RemoteStorageSetUserPublishedFileActionResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_nPublishedFileId);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eAction);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<RemoteStorageEnumeratePublishedFilesByUserActionResult_t> {
  enum { Size = 616 };
  unsigned char data[616];
  explicit LegacyPayload(const RemoteStorageEnumeratePublishedFilesByUserActionResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eAction);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgPublishedFileId) / sizeof(source.m_rgPublishedFileId[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgPublishedFileId[i]);
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 16 + i * 8, &value, sizeof(value));
    }
    static_assert(sizeof(source.m_rgRTimeUpdated) / sizeof(source.m_rgRTimeUpdated[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned int value = static_cast<unsigned int>(source.m_rgRTimeUpdated[i]);
      static_assert(sizeof(value) == 4, "legacy array element width");
      memcpy(data + 416 + i * 4, &value, sizeof(value));
    }
  }
};
template <> struct LegacyPayload<RemoteStorageEnumerateWorkshopFilesResult_t> {
  enum { Size = 616 };
  unsigned char data[616];
  explicit LegacyPayload(const RemoteStorageEnumerateWorkshopFilesResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgPublishedFileId) / sizeof(source.m_rgPublishedFileId[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgPublishedFileId[i]);
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 16 + i * 8, &value, sizeof(value));
    }
    static_assert(sizeof(source.m_rgScore) / sizeof(source.m_rgScore[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      float value = static_cast<float>(source.m_rgScore[i]);
      static_assert(sizeof(value) == 4, "legacy array element width");
      memcpy(data + 416 + i * 4, &value, sizeof(value));
    }
  }
};
template <> struct LegacyPayload<PersonaStateChange_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const PersonaStateChange_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nChangeFlags);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameOverlayActivated_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const GameOverlayActivated_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_bActive);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameServerChangeRequested_t> {
  enum { Size = 128 };
  unsigned char data[128];
  explicit LegacyPayload(const GameServerChangeRequested_t& source) : data{} {
    static_assert(sizeof(source.m_rgchServer) >= 64, "legacy string bound");
    memcpy(data + 0, source.m_rgchServer, 64);
    static_assert(sizeof(source.m_rgchPassword) >= 64, "legacy string bound");
    memcpy(data + 64, source.m_rgchPassword, 64);
  }
};
template <> struct LegacyPayload<GameLobbyJoinRequested_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GameLobbyJoinRequested_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDLobby.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDFriend.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<AvatarImageLoaded_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const AvatarImageLoaded_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_iImage);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_iWide);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_iTall);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ClanOfficerListResponse_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const ClanOfficerListResponse_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDClan.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cOfficers);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bSuccess);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<FriendRichPresenceUpdate_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const FriendRichPresenceUpdate_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDFriend.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameRichPresenceJoinRequested_t> {
  enum { Size = 264 };
  unsigned char data[264];
  explicit LegacyPayload(const GameRichPresenceJoinRequested_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDFriend.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchConnect) >= 256, "legacy string bound");
    memcpy(data + 8, source.m_rgchConnect, 256);
  }
};
template <> struct LegacyPayload<GameConnectedClanChatMsg_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const GameConnectedClanChatMsg_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDClanChat.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_iMessageID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameConnectedChatJoin_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GameConnectedChatJoin_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDClanChat.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameConnectedChatLeave_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const GameConnectedChatLeave_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDClanChat.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bKicked);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bDropped);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 17, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<DownloadClanActivityCountsResult_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const DownloadClanActivityCountsResult_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_bSuccess);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<JoinClanChatRoomCompletionResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const JoinClanChatRoomCompletionResult_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDClanChat.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eChatRoomEnterResponse);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameConnectedFriendChatMsg_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GameConnectedFriendChatMsg_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_iMessageID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<FriendsGetFollowerCount_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const FriendsGetFollowerCount_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<FriendsIsFollowing_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const FriendsIsFollowing_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bIsFollowing);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<FriendsEnumerateFollowingList_t> {
  enum { Size = 416 };
  unsigned char data[416];
  explicit LegacyPayload(const FriendsEnumerateFollowingList_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgSteamID) / sizeof(source.m_rgSteamID[0]) == 50, "legacy array count");
    for (unsigned i = 0; i < 50; ++i) {
      unsigned long long value = static_cast<unsigned long long>(source.m_rgSteamID[i].ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy array element width");
      memcpy(data + 8 + i * 8, &value, sizeof(value));
    }
    { int value = static_cast<int>(source.m_nResultsReturned);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 408, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nTotalResultCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 412, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<SteamServersConnected_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const SteamServersConnected_t& source) : data{} {
  }
};
template <> struct LegacyPayload<SteamServerConnectFailure_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const SteamServerConnectFailure_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<SteamServersDisconnected_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const SteamServersDisconnected_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ValidateAuthTicketResponse_t> {
  enum { Size = 12 };
  unsigned char data[12];
  explicit LegacyPayload(const ValidateAuthTicketResponse_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eAuthSessionResponse);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSClientApprove_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const GSClientApprove_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSClientDeny_t> {
  enum { Size = 144 };
  unsigned char data[144];
  explicit LegacyPayload(const GSClientDeny_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eDenyReason);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchOptionalText) >= 128, "legacy string bound");
    memcpy(data + 12, source.m_rgchOptionalText, 128);
  }
};
template <> struct LegacyPayload<GSClientKick_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GSClientKick_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamID.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eDenyReason);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSClientAchievementStatus_t> {
  enum { Size = 144 };
  unsigned char data[144];
  explicit LegacyPayload(const GSClientAchievementStatus_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    static_assert(sizeof(source.m_pchAchievement) >= 128, "legacy string bound");
    memcpy(data + 8, source.m_pchAchievement, 128);
    { unsigned char value = static_cast<unsigned char>(source.m_bUnlocked);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 136, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSPolicyResponse_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const GSPolicyResponse_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_bSecure);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSGameplayStats_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GSGameplayStats_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nRank);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unTotalConnects);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unTotalMinutesPlayed);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSClientGroupStatus_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const GSClientGroupStatus_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamIDGroup.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bMember);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bOfficer);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 17, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSReputation_t> {
  enum { Size = 40 };
  unsigned char data[40];
  explicit LegacyPayload(const GSReputation_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unReputationScore);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bBanned);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unBannedIP);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    { unsigned short value = static_cast<unsigned short>(source.m_usBannedPort);
      static_assert(sizeof(value) == 2, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulBannedGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 24, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unBanExpires);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 32, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<AssociateWithClanResult_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const AssociateWithClanResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ComputeNewPlayerCompatibilityResult_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const ComputeNewPlayerCompatibilityResult_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cPlayersThatDontLikeCandidate);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cPlayersThatCandidateDoesntLike);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cClanPlayersThatDontLikeCandidate);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_SteamIDCandidate.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSStatsReceived_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GSStatsReceived_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSStatsStored_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GSStatsStored_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GSStatsUnloaded_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const GSStatsUnloaded_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<HTTPRequestCompleted_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const HTTPRequestCompleted_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hRequest);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulContextValue);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_bRequestSuccessful);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eStatusCode);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<HTTPRequestHeadersReceived_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const HTTPRequestHeadersReceived_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hRequest);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulContextValue);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<HTTPRequestDataReceived_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const HTTPRequestDataReceived_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hRequest);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulContextValue);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_cOffset);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_cBytesReceived);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<FavoritesListChanged_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const FavoritesListChanged_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_nIP);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nQueryPort);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nConnPort);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nFlags);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bAdd);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyInvite_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyInvite_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDUser);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyEnter_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyEnter_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_rgfChatPermissions);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bLocked);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_EChatRoomEnterResponse);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyDataUpdate_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyDataUpdate_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDMember);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bSuccess);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyChatUpdate_t> {
  enum { Size = 32 };
  unsigned char data[32];
  explicit LegacyPayload(const LobbyChatUpdate_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDUserChanged);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDMakingChange);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_rgfChatMemberStateChange);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 24, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyChatMsg_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyChatMsg_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDUser);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_eChatEntryType);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_iChatID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyGameCreated_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyGameCreated_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDGameServer);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unIP);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned short value = static_cast<unsigned short>(source.m_usPort);
      static_assert(sizeof(value) == 2, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyMatchList_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const LobbyMatchList_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_nLobbiesMatching);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyKicked_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LobbyKicked_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDAdmin);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bKickedDueToDisconnect);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LobbyCreated_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const LobbyCreated_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulSteamIDLobby);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<P2PSessionConnectFail_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const P2PSessionConnectFail_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDRemote.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_eP2PSessionError);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<P2PSessionRequest_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const P2PSessionRequest_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDRemote.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<SocketStatusCallback_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const SocketStatusCallback_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hSocket);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_hListenSocket);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDRemote.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eSNetSocketState);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ScreenshotReady_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const ScreenshotReady_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hLocal);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ScreenshotRequested_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const ScreenshotRequested_t& source) : data{} {
  }
};
template <> struct LegacyPayload<UserStatsReceived_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const UserStatsReceived_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<UserStatsStored_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const UserStatsStored_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<UserAchievementStored_t> {
  enum { Size = 152 };
  unsigned char data[152];
  explicit LegacyPayload(const UserAchievementStored_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bGroupAchievement);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchAchievementName) >= 128, "legacy string bound");
    memcpy(data + 9, source.m_rgchAchievementName, 128);
    { unsigned int value = static_cast<unsigned int>(source.m_nCurProgress);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 140, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_nMaxProgress);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 144, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LeaderboardFindResult_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const LeaderboardFindResult_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_hSteamLeaderboard);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bLeaderboardFound);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LeaderboardScoresDownloaded_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const LeaderboardScoresDownloaded_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_hSteamLeaderboard);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hSteamLeaderboardEntries);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cEntryCount);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LeaderboardScoreUploaded_t> {
  enum { Size = 32 };
  unsigned char data[32];
  explicit LegacyPayload(const LeaderboardScoreUploaded_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_bSuccess);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hSteamLeaderboard);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nScore);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bScoreChanged);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 20, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nGlobalRankNew);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 24, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nGlobalRankPrevious);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 28, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<LeaderboardUGCSet_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const LeaderboardUGCSet_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_hSteamLeaderboard);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<NumberOfCurrentPlayers_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const NumberOfCurrentPlayers_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_bSuccess);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_cPlayers);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<UserStatsUnloaded_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const UserStatsUnloaded_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_steamIDUser.ConvertToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<UserAchievementIconFetched_t> {
  enum { Size = 144 };
  unsigned char data[144];
  explicit LegacyPayload(const UserAchievementIconFetched_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID.ToUint64());
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    static_assert(sizeof(source.m_rgchAchievementName) >= 128, "legacy string bound");
    memcpy(data + 8, source.m_rgchAchievementName, 128);
    { unsigned char value = static_cast<unsigned char>(source.m_bAchieved);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 136, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_nIconHandle);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 140, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GlobalAchievementPercentagesReady_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GlobalAchievementPercentagesReady_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GlobalStatsReceived_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const GlobalStatsReceived_t& source) : data{} {
    { unsigned long long value = static_cast<unsigned long long>(source.m_nGameID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<ClientGameServerDeny_t> {
  enum { Size = 16 };
  unsigned char data[16];
  explicit LegacyPayload(const ClientGameServerDeny_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_uAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unGameServerIP);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
    { unsigned short value = static_cast<unsigned short>(source.m_usGameServerPort);
      static_assert(sizeof(value) == 2, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned short value = static_cast<unsigned short>(source.m_bSecure);
      static_assert(sizeof(value) == 2, "legacy scalar width");
      memcpy(data + 10, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_uReason);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 12, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<IPCFailure_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const IPCFailure_t& source) : data{} {
    { int value = static_cast<int>(source.m_eFailureType);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<MicroTxnAuthorizationResponse_t> {
  enum { Size = 24 };
  unsigned char data[24];
  explicit LegacyPayload(const MicroTxnAuthorizationResponse_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_unAppID);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned long long value = static_cast<unsigned long long>(source.m_ulOrderID);
      static_assert(sizeof(value) == 8, "legacy scalar width");
      memcpy(data + 8, &value, sizeof(value)); }
    { unsigned char value = static_cast<unsigned char>(source.m_bAuthorized);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 16, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<EncryptedAppTicketResponse_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const EncryptedAppTicketResponse_t& source) : data{} {
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GetAuthSessionTicketResponse_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const GetAuthSessionTicketResponse_t& source) : data{} {
    { unsigned int value = static_cast<unsigned int>(source.m_hAuthTicket);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { int value = static_cast<int>(source.m_eResult);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GameWebCallback_t> {
  enum { Size = 256 };
  unsigned char data[256];
  explicit LegacyPayload(const GameWebCallback_t& source) : data{} {
    static_assert(sizeof(source.m_szURL) >= 256, "legacy string bound");
    memcpy(data + 0, source.m_szURL, 256);
  }
};
template <> struct LegacyPayload<IPCountry_t> {
  enum { Size = 0 };
  unsigned char data[1];
  explicit LegacyPayload(const IPCountry_t& source) : data{} {
  }
};
template <> struct LegacyPayload<LowBatteryPower_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const LowBatteryPower_t& source) : data{} {
    { unsigned char value = static_cast<unsigned char>(source.m_nMinutesBatteryLeft);
      static_assert(sizeof(value) == 1, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<SteamShutdown_t> {
  enum { Size = 1 };
  unsigned char data[1];
  explicit LegacyPayload(const SteamShutdown_t& source) : data{} {
  }
};
template <> struct LegacyPayload<CheckFileSignature_t> {
  enum { Size = 4 };
  unsigned char data[4];
  explicit LegacyPayload(const CheckFileSignature_t& source) : data{} {
    { int value = static_cast<int>(source.m_eCheckFileSignature);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
  }
};
template <> struct LegacyPayload<GamepadTextInputDismissed_t> {
  enum { Size = 8 };
  unsigned char data[8];
  explicit LegacyPayload(const GamepadTextInputDismissed_t& source) : data{} {
    { int value = static_cast<int>(source.m_bSubmitted);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 0, &value, sizeof(value)); }
    { unsigned int value = static_cast<unsigned int>(source.m_unSubmittedText);
      static_assert(sizeof(value) == 4, "legacy scalar width");
      memcpy(data + 4, &value, sizeof(value)); }
  }
};
}
