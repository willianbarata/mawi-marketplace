// Metro no monorepo: o Expo detecta o workspace pnpm e observa os pacotes de packages/*.
const { getDefaultConfig } = require('expo/metro-config');

module.exports = getDefaultConfig(__dirname);
