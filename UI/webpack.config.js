const path = require("path");
const webpack = require("webpack");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");
const { version } = require("./package.json");

module.exports = {
    mode: "production",
    entry: { CityStockMarket: "./src/index.tsx" },
    output: {
        path: path.resolve(__dirname, "dist"),
        filename: "[name].mjs",
        publicPath: "coui://ui-mods/",
        library: { type: "module" },
        clean: true
    },
    experiments: { outputModule: true },
    externalsType: "window",
    externals: {
        react: "React",
        "react-dom": "ReactDOM",
        "cs2/api": "cs2/api",
        "cs2/input": "cs2/input",
        "cs2/l10n": "cs2/l10n",
        "cs2/ui": "cs2/ui"
    },
    resolve: { extensions: [".tsx", ".ts", ".js"] },
    module: {
        rules: [
            { test: /\.tsx?$/, use: "ts-loader", exclude: /node_modules/ },
            { test: /\.css$/, use: [MiniCssExtractPlugin.loader, "css-loader"] },
            { test: /\.png$/, type: "asset/resource", generator: { filename: "[name][ext]" } }
        ]
    },
    plugins: [
        new MiniCssExtractPlugin({ filename: "[name].css" }),
        new webpack.BannerPlugin({
            stage: webpack.Compilation.PROCESS_ASSETS_STAGE_REPORT,
            banner: `Cities: Skylines II UI Module\nId: CityStockMarket\nAuthor: CityStockMarket\nVersion: ${version}\nDependencies: `
        })
    ]
};
