namespace Glacier.Game.Rendering;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

public sealed unsafe partial class GpuSpriteRenderer
{
    private const int VkFramesInFlight = 2;

    // Vulkan constants
    private const int VK_SUCCESS = 0;
    private const int VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO = 12;
    private const int VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO = 5;
    private const int VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO = 14;
    private const int VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO = 15;
    private const int VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO = 16;
    private const int VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO = 18;
    private const int VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO = 19;
    private const int VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO = 20;
    private const int VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO = 22;
    private const int VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO = 23;
    private const int VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO = 24;
    private const int VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO = 26;
    private const int VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO = 27;
    private const int VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO = 28;
    private const int VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO = 30;
    private const int VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO = 31;
    private const int VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO = 32;
    private const int VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO = 33;
    private const int VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO = 34;
    private const int VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET = 35;
    private const int VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO = 37;
    private const int VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO = 38;
    private const int VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO = 39;
    private const int VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO = 40;
    private const int VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO = 42;
    private const int VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO = 43;
    private const int VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER = 45;
    private const int VK_STRUCTURE_TYPE_SUBMIT_INFO = 4;
    private const int VK_STRUCTURE_TYPE_FENCE_CREATE_INFO = 8;

    private delegate* unmanaged<IntPtr, byte*, IntPtr> _vkGetDeviceProcAddr;
    private delegate* unmanaged<IntPtr, int> _vkDeviceWaitIdle;
    private delegate* unmanaged<IntPtr, VkPhysicalDeviceMemoryProperties*, void> _vkGetPhysicalDeviceMemoryProperties;

    private delegate* unmanaged<IntPtr, VkBufferCreateInfo*, IntPtr, out ulong, int> _vkCreateBuffer;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyBuffer;
    private delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void> _vkGetBufferMemoryRequirements;
    private delegate* unmanaged<IntPtr, VkMemoryAllocateInfo*, IntPtr, out ulong, int> _vkAllocateMemory;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkFreeMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _vkBindBufferMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int> _vkMapMemory;
    private delegate* unmanaged<IntPtr, ulong, void> _vkUnmapMemory;

    private delegate* unmanaged<IntPtr, VkImageCreateInfo*, IntPtr, out ulong, int> _vkCreateImage;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyImage;
    private delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void> _vkGetImageMemoryRequirements;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _vkBindImageMemory;
    private delegate* unmanaged<IntPtr, VkImageViewCreateInfo*, IntPtr, out ulong, int> _vkCreateImageView;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyImageView;
    private delegate* unmanaged<IntPtr, VkSamplerCreateInfo*, IntPtr, out ulong, int> _vkCreateSampler;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroySampler;

    private delegate* unmanaged<IntPtr, VkShaderModuleCreateInfo*, IntPtr, out ulong, int> _vkCreateShaderModule;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyShaderModule;
    private delegate* unmanaged<IntPtr, VkDescriptorSetLayoutCreateInfo*, IntPtr, out ulong, int> _vkCreateDescriptorSetLayout;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyDescriptorSetLayout;
    private delegate* unmanaged<IntPtr, VkPipelineLayoutCreateInfo*, IntPtr, out ulong, int> _vkCreatePipelineLayout;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyPipelineLayout;
    private delegate* unmanaged<IntPtr, VkRenderPassCreateInfo*, IntPtr, out ulong, int> _vkCreateRenderPass;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyRenderPass;
    private delegate* unmanaged<IntPtr, ulong, uint, VkGraphicsPipelineCreateInfo*, IntPtr, out ulong, int> _vkCreateGraphicsPipelines;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyPipeline;

    private delegate* unmanaged<IntPtr, VkDescriptorPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateDescriptorPool;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyDescriptorPool;
    private delegate* unmanaged<IntPtr, VkDescriptorSetAllocateInfo*, ulong*, int> _vkAllocateDescriptorSets;
    private delegate* unmanaged<IntPtr, uint, VkWriteDescriptorSet*, uint, IntPtr, void> _vkUpdateDescriptorSets;

    private delegate* unmanaged<IntPtr, VkFramebufferCreateInfo*, IntPtr, out ulong, int> _vkCreateFramebuffer;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyFramebuffer;

    private delegate* unmanaged<IntPtr, VkCommandPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateCommandPool;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyCommandPool;
    private delegate* unmanaged<IntPtr, VkCommandBufferAllocateInfo*, IntPtr*, int> _vkAllocateCommandBuffers;
    private delegate* unmanaged<IntPtr, uint, int> _vkResetCommandBuffer;
    private delegate* unmanaged<IntPtr, VkCommandBufferBeginInfo*, int> _vkBeginCommandBuffer;
    private delegate* unmanaged<IntPtr, int> _vkEndCommandBuffer;

    private delegate* unmanaged<IntPtr, VkRenderPassBeginInfo*, int, void> _vkCmdBeginRenderPass;
    private delegate* unmanaged<IntPtr, void> _vkCmdEndRenderPass;
    private delegate* unmanaged<IntPtr, int, ulong, void> _vkCmdBindPipeline;
    private delegate* unmanaged<IntPtr, int, ulong, uint, uint, ulong*, uint, uint*, void> _vkCmdBindDescriptorSets;
    private delegate* unmanaged<IntPtr, uint, uint, VkViewport*, void> _vkCmdSetViewport;
    private delegate* unmanaged<IntPtr, uint, uint, VkRect2D*, void> _vkCmdSetScissor;
    private delegate* unmanaged<IntPtr, ulong, uint, uint, uint, void*, void> _vkCmdPushConstants;
    private delegate* unmanaged<IntPtr, uint, uint, uint, uint, void> _vkCmdDraw;
    private delegate* unmanaged<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VkImageMemoryBarrier*, void> _vkCmdPipelineBarrier;
    private delegate* unmanaged<IntPtr, ulong, ulong, int, uint, VkBufferImageCopy*, void> _vkCmdCopyBufferToImage;

    private delegate* unmanaged<IntPtr, VkFenceCreateInfo*, IntPtr, out ulong, int> _vkCreateFence;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyFence;
    private delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int> _vkWaitForFences;
    private delegate* unmanaged<IntPtr, uint, ulong*, int> _vkResetFences;
    private delegate* unmanaged<IntPtr, uint, VkSubmitInfo*, ulong, int> _vkQueueSubmit;

    private const ulong VkStagingOffsetAlignment = 512;

    private readonly ulong[] _vkTexDescSets = new ulong[VkFramesInFlight * MaxTextures];
    private ulong _vkUploadStagingBuf;
    private ulong _vkUploadStagingMem;
    private ulong _vkUploadStagingBytes;
    private void* _vkUploadStagingMapped;

    [StructLayout(LayoutKind.Sequential)] private struct VkExtent2D { public uint width, height; }
    [StructLayout(LayoutKind.Sequential)] private struct VkExtent3D { public uint width, height, depth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkOffset2D { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct VkOffset3D { public int x, y, z; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRect2D { public VkOffset2D offset; public VkExtent2D extent; }
    [StructLayout(LayoutKind.Sequential)] private struct VkViewport { public float x, y, width, height, minDepth, maxDepth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryType { public uint propertyFlags, heapIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryHeap { public ulong size; public uint flags, pad; }

    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceMemoryProperties
    {
        public uint memoryTypeCount;
        public VkMemoryType mt0, mt1, mt2, mt3, mt4, mt5, mt6, mt7, mt8, mt9, mt10, mt11, mt12, mt13, mt14, mt15,
            mt16, mt17, mt18, mt19, mt20, mt21, mt22, mt23, mt24, mt25, mt26, mt27, mt28, mt29, mt30, mt31;
        public uint memoryHeapCount;
        public VkMemoryHeap mh0, mh1, mh2, mh3, mh4, mh5, mh6, mh7, mh8, mh9, mh10, mh11, mh12, mh13, mh14, mh15;
    }

    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryRequirements { public ulong size, alignment; public uint memoryTypeBits, pad; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong allocationSize; public uint memoryTypeIndex, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong size; public uint usage; public int sharingMode; public uint queueFamilyIndexCount, pad3; public IntPtr pQueueFamilyIndices; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int imageType, format; public VkExtent3D extent; public uint mipLevels, arrayLayers; public int samples, tiling; public uint usage; public int sharingMode; public uint queueFamilyIndexCount, pad3; public IntPtr pQueueFamilyIndices; public int initialLayout, pad4; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageSubresourceRange { public uint aspectMask, baseMipLevel, levelCount, baseArrayLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageViewCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong image; public int viewType, format; public uint r, g, b, a; public VkImageSubresourceRange subresourceRange; public uint pad3; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSamplerCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int magFilter, minFilter, mipmapMode, addressModeU, addressModeV, addressModeW; public float mipLodBias; public uint anisotropyEnable; public float maxAnisotropy; public uint compareEnable; public int compareOp; public float minLod, maxLod; public int borderColor; public uint unnormalizedCoordinates; }
    [StructLayout(LayoutKind.Sequential)] private struct VkShaderModuleCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public nuint codeSize; public IntPtr pCode; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetLayoutBinding { public uint binding; public int descriptorType; public uint descriptorCount, stageFlags; public IntPtr pImmutableSamplers; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetLayoutCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, bindingCount; public VkDescriptorSetLayoutBinding* pBindings; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPushConstantRange { public uint stageFlags, offset, size; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineLayoutCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, setLayoutCount; public ulong* pSetLayouts; public uint pushConstantRangeCount, pad2; public VkPushConstantRange* pPushConstantRanges; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorPoolSize { public int type; public uint descriptorCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorPoolCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, maxSets; public uint poolSizeCount, pad2; public VkDescriptorPoolSize* pPoolSizes; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong descriptorPool; public uint descriptorSetCount, pad2; public ulong* pSetLayouts; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorBufferInfo { public ulong buffer, offset, range; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorImageInfo { public ulong sampler, imageView; public int imageLayout, pad; }
    [StructLayout(LayoutKind.Sequential)] private struct VkWriteDescriptorSet { public int sType, pad; public IntPtr pNext; public ulong dstSet; public uint dstBinding, dstArrayElement, descriptorCount; public int descriptorType; public VkDescriptorImageInfo* pImageInfo; public VkDescriptorBufferInfo* pBufferInfo; public IntPtr pTexelBufferView; }
    [StructLayout(LayoutKind.Sequential)] private struct VkAttachmentDescription { public uint flags; public int format, samples, loadOp, storeOp, stencilLoadOp, stencilStoreOp, initialLayout, finalLayout; }
    [StructLayout(LayoutKind.Sequential)] private struct VkAttachmentReference { public uint attachment; public int layout; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubpassDescription { public uint flags; public int pipelineBindPoint; public uint inputAttachmentCount, pad; public IntPtr pInputAttachments; public uint colorAttachmentCount, pad2; public VkAttachmentReference* pColorAttachments; public IntPtr pResolveAttachments, pDepthStencilAttachment; public uint preserveAttachmentCount, pad3; public IntPtr pPreserveAttachments; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubpassDependency { public uint srcSubpass, dstSubpass, srcStageMask, dstStageMask, srcAccessMask, dstAccessMask, dependencyFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRenderPassCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, attachmentCount; public VkAttachmentDescription* pAttachments; public uint subpassCount, pad2; public VkSubpassDescription* pSubpasses; public uint dependencyCount, pad3; public VkSubpassDependency* pDependencies; }
    [StructLayout(LayoutKind.Sequential)] private struct VkFramebufferCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong renderPass; public uint attachmentCount, pad3; public ulong* pAttachments; public uint width, height, layers, pad4; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandPoolCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, queueFamilyIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong commandPool; public int level; public uint commandBufferCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferBeginInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public IntPtr pInheritanceInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct VkClearValue { public float r, g, b, a; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRenderPassBeginInfo { public int sType, pad; public IntPtr pNext; public ulong renderPass, framebuffer; public VkRect2D renderArea; public uint clearValueCount, pad2; public VkClearValue* pClearValues; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageSubresourceLayers { public uint aspectMask, mipLevel, baseArrayLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferImageCopy { public ulong bufferOffset; public uint bufferRowLength, bufferImageHeight; public VkImageSubresourceLayers imageSubresource; public VkOffset3D imageOffset; public VkExtent3D imageExtent; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageMemoryBarrier { public int sType, pad; public IntPtr pNext; public uint srcAccessMask, dstAccessMask; public int oldLayout, newLayout; public uint srcQueueFamilyIndex, dstQueueFamilyIndex; public ulong image; public VkImageSubresourceRange subresourceRange; public uint pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkFenceCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubmitInfo { public int sType, pad; public IntPtr pNext; public uint waitSemaphoreCount, pad2; public ulong* pWaitSemaphores; public uint* pWaitDstStageMask; public uint commandBufferCount, pad3; public IntPtr* pCommandBuffers; public uint signalSemaphoreCount, pad4; public ulong* pSignalSemaphores; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineShaderStageCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, stage; public ulong module; public byte* pName; public IntPtr pSpecializationInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineVertexInputStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, vertexBindingDescriptionCount; public IntPtr pVertexBindingDescriptions; public uint vertexAttributeDescriptionCount, pad2; public IntPtr pVertexAttributeDescriptions; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineInputAssemblyStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int topology; public uint primitiveRestartEnable, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineViewportStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, viewportCount; public IntPtr pViewports; public uint scissorCount, pad2; public IntPtr pScissors; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineRasterizationStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, depthClampEnable, rasterizerDiscardEnable; public int polygonMode; public uint cullMode; public int frontFace; public uint depthBiasEnable; public float depthBiasConstantFactor, depthBiasClamp, depthBiasSlopeFactor, lineWidth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineMultisampleStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int rasterizationSamples; public uint sampleShadingEnable; public float minSampleShading; public IntPtr pSampleMask; public uint alphaToCoverageEnable, alphaToOneEnable; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineColorBlendAttachmentState { public uint blendEnable; public int srcColorBlendFactor, dstColorBlendFactor, colorBlendOp, srcAlphaBlendFactor, dstAlphaBlendFactor, alphaBlendOp; public uint colorWriteMask; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineColorBlendStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, logicOpEnable; public int logicOp; public uint attachmentCount; public VkPipelineColorBlendAttachmentState* pAttachments; public float b0, b1, b2, b3; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineDynamicStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, dynamicStateCount; public int* pDynamicStates; }
    [StructLayout(LayoutKind.Sequential)] private struct VkGraphicsPipelineCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, stageCount; public VkPipelineShaderStageCreateInfo* pStages; public VkPipelineVertexInputStateCreateInfo* pVertexInputState; public VkPipelineInputAssemblyStateCreateInfo* pInputAssemblyState; public IntPtr pTessellationState; public VkPipelineViewportStateCreateInfo* pViewportState; public VkPipelineRasterizationStateCreateInfo* pRasterizationState; public VkPipelineMultisampleStateCreateInfo* pMultisampleState; public IntPtr pDepthStencilState; public VkPipelineColorBlendStateCreateInfo* pColorBlendState; public VkPipelineDynamicStateCreateInfo* pDynamicState; public ulong layout, renderPass; public uint subpass, pad2; public ulong basePipelineHandle; public int basePipelineIndex, pad3; }

    private void InitializeVulkan()
    {
        _vkDevice = _swapchain.NativeDevice;
        _vkPhysDevice = _swapchain.NativePhysicalDevice;
        _vkQueue = _swapchain.NativeQueue;

        if (!TryLoadVulkanLoader(out _vkLib))
            throw new PlatformNotSupportedException("Vulkan loader (vulkan-1.dll / libvulkan.so.1) is unavailable.");

        if (!NativeLibrary.TryGetExport(_vkLib, "vkGetDeviceProcAddr", out IntPtr gdpa) ||
            !NativeLibrary.TryGetExport(_vkLib, "vkGetPhysicalDeviceMemoryProperties", out IntPtr gpmp))
        {
            throw new PlatformNotSupportedException("Vulkan loader missing vkGetDeviceProcAddr/vkGetPhysicalDeviceMemoryProperties.");
        }

        _vkGetDeviceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)gdpa;
        _vkGetPhysicalDeviceMemoryProperties = (delegate* unmanaged<IntPtr, VkPhysicalDeviceMemoryProperties*, void>)gpmp;

        _vkDeviceWaitIdle = (delegate* unmanaged<IntPtr, int>)GetVkProc("vkDeviceWaitIdle");
        _vkCreateBuffer = (delegate* unmanaged<IntPtr, VkBufferCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateBuffer");
        _vkDestroyBuffer = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyBuffer");
        _vkGetBufferMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void>)GetVkProc("vkGetBufferMemoryRequirements");
        _vkAllocateMemory = (delegate* unmanaged<IntPtr, VkMemoryAllocateInfo*, IntPtr, out ulong, int>)GetVkProc("vkAllocateMemory");
        _vkFreeMemory = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkFreeMemory");
        _vkBindBufferMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)GetVkProc("vkBindBufferMemory");
        _vkMapMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int>)GetVkProc("vkMapMemory");
        _vkUnmapMemory = (delegate* unmanaged<IntPtr, ulong, void>)GetVkProc("vkUnmapMemory");

        _vkCreateImage = (delegate* unmanaged<IntPtr, VkImageCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateImage");
        _vkDestroyImage = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyImage");
        _vkGetImageMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void>)GetVkProc("vkGetImageMemoryRequirements");
        _vkBindImageMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)GetVkProc("vkBindImageMemory");
        _vkCreateImageView = (delegate* unmanaged<IntPtr, VkImageViewCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateImageView");
        _vkDestroyImageView = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyImageView");
        _vkCreateSampler = (delegate* unmanaged<IntPtr, VkSamplerCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateSampler");
        _vkDestroySampler = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroySampler");

        _vkCreateShaderModule = (delegate* unmanaged<IntPtr, VkShaderModuleCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateShaderModule");
        _vkDestroyShaderModule = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyShaderModule");
        _vkCreateDescriptorSetLayout = (delegate* unmanaged<IntPtr, VkDescriptorSetLayoutCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateDescriptorSetLayout");
        _vkDestroyDescriptorSetLayout = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyDescriptorSetLayout");
        _vkCreatePipelineLayout = (delegate* unmanaged<IntPtr, VkPipelineLayoutCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreatePipelineLayout");
        _vkDestroyPipelineLayout = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyPipelineLayout");
        _vkCreateRenderPass = (delegate* unmanaged<IntPtr, VkRenderPassCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateRenderPass");
        _vkDestroyRenderPass = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyRenderPass");
        _vkCreateGraphicsPipelines = (delegate* unmanaged<IntPtr, ulong, uint, VkGraphicsPipelineCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateGraphicsPipelines");
        _vkDestroyPipeline = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyPipeline");

        _vkCreateDescriptorPool = (delegate* unmanaged<IntPtr, VkDescriptorPoolCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateDescriptorPool");
        _vkDestroyDescriptorPool = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyDescriptorPool");
        _vkAllocateDescriptorSets = (delegate* unmanaged<IntPtr, VkDescriptorSetAllocateInfo*, ulong*, int>)GetVkProc("vkAllocateDescriptorSets");
        _vkUpdateDescriptorSets = (delegate* unmanaged<IntPtr, uint, VkWriteDescriptorSet*, uint, IntPtr, void>)GetVkProc("vkUpdateDescriptorSets");

        _vkCreateFramebuffer = (delegate* unmanaged<IntPtr, VkFramebufferCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateFramebuffer");
        _vkDestroyFramebuffer = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyFramebuffer");

        _vkCreateCommandPool = (delegate* unmanaged<IntPtr, VkCommandPoolCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateCommandPool");
        _vkDestroyCommandPool = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyCommandPool");
        _vkAllocateCommandBuffers = (delegate* unmanaged<IntPtr, VkCommandBufferAllocateInfo*, IntPtr*, int>)GetVkProc("vkAllocateCommandBuffers");
        _vkResetCommandBuffer = (delegate* unmanaged<IntPtr, uint, int>)GetVkProc("vkResetCommandBuffer");
        _vkBeginCommandBuffer = (delegate* unmanaged<IntPtr, VkCommandBufferBeginInfo*, int>)GetVkProc("vkBeginCommandBuffer");
        _vkEndCommandBuffer = (delegate* unmanaged<IntPtr, int>)GetVkProc("vkEndCommandBuffer");

        _vkCmdBeginRenderPass = (delegate* unmanaged<IntPtr, VkRenderPassBeginInfo*, int, void>)GetVkProc("vkCmdBeginRenderPass");
        _vkCmdEndRenderPass = (delegate* unmanaged<IntPtr, void>)GetVkProc("vkCmdEndRenderPass");
        _vkCmdBindPipeline = (delegate* unmanaged<IntPtr, int, ulong, void>)GetVkProc("vkCmdBindPipeline");
        _vkCmdBindDescriptorSets = (delegate* unmanaged<IntPtr, int, ulong, uint, uint, ulong*, uint, uint*, void>)GetVkProc("vkCmdBindDescriptorSets");
        _vkCmdSetViewport = (delegate* unmanaged<IntPtr, uint, uint, VkViewport*, void>)GetVkProc("vkCmdSetViewport");
        _vkCmdSetScissor = (delegate* unmanaged<IntPtr, uint, uint, VkRect2D*, void>)GetVkProc("vkCmdSetScissor");
        _vkCmdPushConstants = (delegate* unmanaged<IntPtr, ulong, uint, uint, uint, void*, void>)GetVkProc("vkCmdPushConstants");
        _vkCmdDraw = (delegate* unmanaged<IntPtr, uint, uint, uint, uint, void>)GetVkProc("vkCmdDraw");
        _vkCmdPipelineBarrier = (delegate* unmanaged<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VkImageMemoryBarrier*, void>)GetVkProc("vkCmdPipelineBarrier");
        _vkCmdCopyBufferToImage = (delegate* unmanaged<IntPtr, ulong, ulong, int, uint, VkBufferImageCopy*, void>)GetVkProc("vkCmdCopyBufferToImage");

        _vkCreateFence = (delegate* unmanaged<IntPtr, VkFenceCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateFence");
        _vkDestroyFence = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyFence");
        _vkWaitForFences = (delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int>)GetVkProc("vkWaitForFences");
        _vkResetFences = (delegate* unmanaged<IntPtr, uint, ulong*, int>)GetVkProc("vkResetFences");
        _vkQueueSubmit = (delegate* unmanaged<IntPtr, uint, VkSubmitInfo*, ulong, int>)GetVkProc("vkQueueSubmit");

        _vkCachedFormat = _swapchain.PixelFormat switch
        {
            SwapchainPixelFormat.Bgra8Unorm => 44,
            SwapchainPixelFormat.Rgba16Float => 97,
            SwapchainPixelFormat.R10G10B10A2Unorm => 64,
            _ => 37
        };

        var poolInfo = new VkCommandPoolCreateInfo { sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, flags = 2 /* RESET_COMMAND_BUFFER_BIT */, queueFamilyIndex = 0 };
        ThrowVk(_vkCreateCommandPool(_vkDevice, &poolInfo, IntPtr.Zero, out _vkCmdPool), "vkCreateCommandPool");

        _vkCmdBuffers = new IntPtr[VkFramesInFlight];
        _vkFences = new ulong[VkFramesInFlight];
        _vkInstanceBuffers = new ulong[VkFramesInFlight];
        _vkInstanceMemories = new ulong[VkFramesInFlight];
        _vkInstanceMapped = new IntPtr[VkFramesInFlight];

        var allocInfo = new VkCommandBufferAllocateInfo { sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, commandPool = _vkCmdPool, level = 0, commandBufferCount = VkFramesInFlight };
        fixed (IntPtr* pCmds = _vkCmdBuffers)
        {
            ThrowVk(_vkAllocateCommandBuffers(_vkDevice, &allocInfo, pCmds), "vkAllocateCommandBuffers");
        }

        ulong instBytes = (ulong)sizeof(SpriteInstanceData) * (ulong)_maxInstances;
        var fenceInfo = new VkFenceCreateInfo { sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO, flags = 1 /* SIGNALED */ };
        for (int i = 0; i < VkFramesInFlight; i++)
        {
            ThrowVk(_vkCreateFence(_vkDevice, &fenceInfo, IntPtr.Zero, out _vkFences[i]), "vkCreateFence");
            CreateVkBuffer(instBytes, 0x20 /* STORAGE_BUFFER */, 0x2 | 0x4 /* HOST_VISIBLE | HOST_COHERENT */, out _vkInstanceBuffers[i], out _vkInstanceMemories[i], out void* mapped);
            _vkInstanceMapped[i] = (IntPtr)mapped;
        }

        var samplerInfo = new VkSamplerCreateInfo
        {
            sType = VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO,
            magFilter = 1, minFilter = 1, mipmapMode = 1,
            addressModeU = 2, addressModeV = 2, addressModeW = 2,
            maxAnisotropy = 1f, maxLod = 1f
        };
        ThrowVk(_vkCreateSampler(_vkDevice, &samplerInfo, IntPtr.Zero, out _vkSampler), "vkCreateSampler");

        // Descriptor set layout: binding 0 = SSBO (VS), binding 1 = combined image sampler (FS)
        var bindings = stackalloc VkDescriptorSetLayoutBinding[2];
        bindings[0] = new VkDescriptorSetLayoutBinding { binding = 0, descriptorType = 7 /* STORAGE_BUFFER */, descriptorCount = 1, stageFlags = 1 /* VERTEX */ };
        bindings[1] = new VkDescriptorSetLayoutBinding { binding = 1, descriptorType = 1 /* COMBINED_IMAGE_SAMPLER */, descriptorCount = 1, stageFlags = 0x10 /* FRAGMENT */ };
        var dslInfo = new VkDescriptorSetLayoutCreateInfo { sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = 2, pBindings = bindings };
        ThrowVk(_vkCreateDescriptorSetLayout(_vkDevice, &dslInfo, IntPtr.Zero, out _vkDescSetLayout), "vkCreateDescriptorSetLayout");

        var poolSizes = stackalloc VkDescriptorPoolSize[2];
        poolSizes[0] = new VkDescriptorPoolSize { type = 7, descriptorCount = (uint)(MaxTextures * VkFramesInFlight) };
        poolSizes[1] = new VkDescriptorPoolSize { type = 1, descriptorCount = (uint)(MaxTextures * VkFramesInFlight) };
        var dpInfo = new VkDescriptorPoolCreateInfo { sType = VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, maxSets = (uint)(MaxTextures * VkFramesInFlight), poolSizeCount = 2, pPoolSizes = poolSizes };
        ThrowVk(_vkCreateDescriptorPool(_vkDevice, &dpInfo, IntPtr.Zero, out _vkDescPool), "vkCreateDescriptorPool");

        // Allocate MaxTextures descriptor sets per frame-in-flight so updating current slot never mutates a live peer frame.
        var dslArray = stackalloc ulong[MaxTextures * VkFramesInFlight];
        for (int i = 0; i < MaxTextures * VkFramesInFlight; i++) dslArray[i] = _vkDescSetLayout;
        var dsAlloc = new VkDescriptorSetAllocateInfo { sType = VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = _vkDescPool, descriptorSetCount = (uint)(MaxTextures * VkFramesInFlight), pSetLayouts = dslArray };
        fixed (ulong* pSets = _vkTexDescSets)
        {
            ThrowVk(_vkAllocateDescriptorSets(_vkDevice, &dsAlloc, pSets), "vkAllocateDescriptorSets");
        }

        var pushRange = new VkPushConstantRange { stageFlags = 1 /* VERTEX */, offset = 0, size = (uint)sizeof(SpritePushConstants) };
        ulong dsl = _vkDescSetLayout;
        var plInfo = new VkPipelineLayoutCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, setLayoutCount = 1, pSetLayouts = &dsl, pushConstantRangeCount = 1, pPushConstantRanges = &pushRange };
        ThrowVk(_vkCreatePipelineLayout(_vkDevice, &plInfo, IntPtr.Zero, out _vkPipelineLayout), "vkCreatePipelineLayout");

        var att = new VkAttachmentDescription
        {
            format = _vkCachedFormat,
            samples = 1,
            loadOp = 1,  // CLEAR
            storeOp = 0, // STORE
            stencilLoadOp = 2, // DONT_CARE
            stencilStoreOp = 2,
            initialLayout = 0, // UNDEFINED
            finalLayout = 1000001002 // PRESENT_SRC_KHR
        };
        var colorRef = new VkAttachmentReference { attachment = 0, layout = 2 /* COLOR_ATTACHMENT_OPTIMAL */ };
        var subpass = new VkSubpassDescription { pipelineBindPoint = 0 /* GRAPHICS */, colorAttachmentCount = 1, pColorAttachments = &colorRef };
        var dep = new VkSubpassDependency { srcSubpass = ~0u, dstSubpass = 0, srcStageMask = 0x400 /* COLOR_ATTACHMENT_OUTPUT */, dstStageMask = 0x400, srcAccessMask = 0, dstAccessMask = 0x100 /* COLOR_ATTACHMENT_WRITE */ };
        var rpInfo = new VkRenderPassCreateInfo { sType = VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = 1, pAttachments = &att, subpassCount = 1, pSubpasses = &subpass, dependencyCount = 1, pDependencies = &dep };
        ThrowVk(_vkCreateRenderPass(_vkDevice, &rpInfo, IntPtr.Zero, out _vkRenderPass), "vkCreateRenderPass");

        CreateVkGraphicsPipeline();
        UploadVkTextureSlot(0);
    }

    private void CreateVkGraphicsPipeline()
    {
        byte[] vsSpv = EmbeddedShaders.LoadResource("sprite_vs.spv");
        byte[] psSpv = EmbeddedShaders.LoadResource("sprite_ps.spv");

        ulong vsMod = CreateVkShaderModule(vsSpv);
        ulong psMod = CreateVkShaderModule(psSpv);

        try
        {
            byte* mainName = stackalloc byte[5];
            mainName[0] = (byte)'m'; mainName[1] = (byte)'a'; mainName[2] = (byte)'i'; mainName[3] = (byte)'n'; mainName[4] = 0;

            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = 1 /* VERTEX */, module = vsMod, pName = mainName };
            stages[1] = new VkPipelineShaderStageCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = 0x10 /* FRAGMENT */, module = psMod, pName = mainName };

            var vi = new VkPipelineVertexInputStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO };
            var ia = new VkPipelineInputAssemblyStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO, topology = 3 /* TRIANGLE_LIST */ };
            var vp = new VkPipelineViewportStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO, viewportCount = 1, scissorCount = 1 };
            var rs = new VkPipelineRasterizationStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO, polygonMode = 0, cullMode = 0, frontFace = 0, lineWidth = 1f };
            var ms = new VkPipelineMultisampleStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO, rasterizationSamples = 1 };

            var blendAtt = new VkPipelineColorBlendAttachmentState
            {
                blendEnable = 1,
                srcColorBlendFactor = 6, // SRC_ALPHA
                dstColorBlendFactor = 7, // ONE_MINUS_SRC_ALPHA
                colorBlendOp = 0,        // ADD
                srcAlphaBlendFactor = 1, // ONE
                dstAlphaBlendFactor = 7, // ONE_MINUS_SRC_ALPHA
                alphaBlendOp = 0,
                colorWriteMask = 0xF
            };
            var cb = new VkPipelineColorBlendStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO, attachmentCount = 1, pAttachments = &blendAtt };
            int* dynStates = stackalloc int[2] { 0 /* VIEWPORT */, 1 /* SCISSOR */ };
            var dyn = new VkPipelineDynamicStateCreateInfo { sType = VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO, dynamicStateCount = 2, pDynamicStates = dynStates };

            var gp = new VkGraphicsPipelineCreateInfo
            {
                sType = VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO,
                stageCount = 2,
                pStages = stages,
                pVertexInputState = &vi,
                pInputAssemblyState = &ia,
                pViewportState = &vp,
                pRasterizationState = &rs,
                pMultisampleState = &ms,
                pColorBlendState = &cb,
                pDynamicState = &dyn,
                layout = _vkPipelineLayout,
                renderPass = _vkRenderPass,
                subpass = 0,
                basePipelineIndex = -1
            };

            ThrowVk(_vkCreateGraphicsPipelines(_vkDevice, 0, 1, &gp, IntPtr.Zero, out _vkPipeline), "vkCreateGraphicsPipelines");
        }
        finally
        {
            _vkDestroyShaderModule(_vkDevice, vsMod, IntPtr.Zero);
            _vkDestroyShaderModule(_vkDevice, psMod, IntPtr.Zero);
        }
    }

    private ulong CreateVkShaderModule(byte[] spv)
    {
        fixed (byte* pCode = spv)
        {
            var info = new VkShaderModuleCreateInfo { sType = VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, codeSize = (nuint)spv.Length, pCode = (IntPtr)pCode };
            ThrowVk(_vkCreateShaderModule(_vkDevice, &info, IntPtr.Zero, out ulong mod), "vkCreateShaderModule");
            return mod;
        }
    }

    private void UploadVkTextureSlot(int slot)
    {
        var tex = _cpuTextures[slot];
        if (tex == null) return;

        if (_vkImageViews[slot] != 0) { _vkDestroyImageView(_vkDevice, _vkImageViews[slot], IntPtr.Zero); _vkImageViews[slot] = 0; }
        if (_vkImages[slot] != 0) { _vkDestroyImage(_vkDevice, _vkImages[slot], IntPtr.Zero); _vkImages[slot] = 0; }
        if (_vkImageMemories[slot] != 0) { _vkFreeMemory(_vkDevice, _vkImageMemories[slot], IntPtr.Zero); _vkImageMemories[slot] = 0; }

        var imgInfo = new VkImageCreateInfo
        {
            sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO,
            imageType = 1, // 2D
            format = 37,   // R8G8B8A8_UNORM
            extent = new VkExtent3D { width = (uint)tex.Width, height = (uint)tex.Height, depth = 1 },
            mipLevels = 1,
            arrayLayers = 1,
            samples = 1,
            tiling = 0, // OPTIMAL
            usage = 0x2 | 0x4, // TRANSFER_DST | SAMPLED
            sharingMode = 0,
            initialLayout = 0
        };
        ThrowVk(_vkCreateImage(_vkDevice, &imgInfo, IntPtr.Zero, out _vkImages[slot]), "vkCreateImage");
        _vkGetImageMemoryRequirements(_vkDevice, _vkImages[slot], out VkMemoryRequirements req);
        uint memType = FindVkMemoryType(req.memoryTypeBits, 0x1 /* DEVICE_LOCAL */);
        var alloc = new VkMemoryAllocateInfo { sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, allocationSize = req.size, memoryTypeIndex = memType };
        ThrowVk(_vkAllocateMemory(_vkDevice, &alloc, IntPtr.Zero, out _vkImageMemories[slot]), "vkAllocateMemory(Image)");
        ThrowVk(_vkBindImageMemory(_vkDevice, _vkImages[slot], _vkImageMemories[slot], 0), "vkBindImageMemory");

        var ivInfo = new VkImageViewCreateInfo
        {
            sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO,
            image = _vkImages[slot],
            viewType = 1,
            format = 37,
            subresourceRange = new VkImageSubresourceRange { aspectMask = 1, baseMipLevel = 0, levelCount = 1, baseArrayLayer = 0, layerCount = 1 }
        };
        ThrowVk(_vkCreateImageView(_vkDevice, &ivInfo, IntPtr.Zero, out _vkImageViews[slot]), "vkCreateImageView");
    }

    private void RenderAndPresentVulkan(in SwapchainNativeTarget target)
    {
        int slot = _vkFrameSlot;
        ulong fence = _vkFences[slot];
        ThrowVk(_vkWaitForFences(_vkDevice, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
        ThrowVk(_vkResetFences(_vkDevice, 1, &fence), "vkResetFences");

        // Stage dirty textures and update only this frame slot's descriptor sets.
        ulong totalDirtyBytes = 0;
        bool needsStagingResize = false;
        bool hasTextureReplace = false;
        for (int t = 0; t < MaxTextures; t++)
        {
            if (_textureDirty[t] && _cpuTextures[t] != null)
            {
                if (t != 0 && (_vkImageViews[t] != 0 || _vkImages[t] != 0 || _vkImageMemories[t] != 0))
                    hasTextureReplace = true;
                totalDirtyBytes = checked(totalDirtyBytes + AlignUp(_cpuTextures[t]!.ByteSize, VkStagingOffsetAlignment));
            }
        }
        needsStagingResize = totalDirtyBytes > _vkUploadStagingBytes && totalDirtyBytes > 0;
        if (hasTextureReplace || needsStagingResize)
        {
            WaitPeerVkFences(slot);
        }
        for (int t = 0; t < MaxTextures; t++)
        {
            if (_textureDirty[t] && _cpuTextures[t] != null && t != 0)
            {
                UploadVkTextureSlot(t);
            }
        }
        if (needsStagingResize)
        {
            if (_vkUploadStagingBuf != 0)
            {
                _vkUnmapMemory(_vkDevice, _vkUploadStagingMem);
                _vkDestroyBuffer(_vkDevice, _vkUploadStagingBuf, IntPtr.Zero);
                _vkFreeMemory(_vkDevice, _vkUploadStagingMem, IntPtr.Zero);
            }
            _vkUploadStagingBytes = Math.Max(totalDirtyBytes, 1024 * 1024);
            CreateVkBuffer(_vkUploadStagingBytes, 0x1 /* TRANSFER_SRC */, 0x2 | 0x4, out _vkUploadStagingBuf, out _vkUploadStagingMem, out _vkUploadStagingMapped);
        }

        if (_frameInstanceCount > 0)
        {
            nuint copyBytes = checked((nuint)sizeof(SpriteInstanceData) * (nuint)_frameInstanceCount);
            Buffer.MemoryCopy(_frameInstances, (void*)_vkInstanceMapped[slot], copyBytes, copyBytes);
        }

        IntPtr cmd = _vkCmdBuffers[slot];
        ThrowVk(_vkResetCommandBuffer(cmd, 0), "vkResetCommandBuffer");
        var beginInfo = new VkCommandBufferBeginInfo { sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, flags = 1 };
        ThrowVk(_vkBeginCommandBuffer(cmd, &beginInfo), "vkBeginCommandBuffer");

        ulong stagingOffset = 0;
        for (int t = 0; t < MaxTextures; t++)
        {
            if (!_textureDirty[t] || _cpuTextures[t] == null) continue;
            var tex = _cpuTextures[t]!;
            _textureDirty[t] = false;

            fixed (byte* pSrc = tex.AsBytes())
            {
                Buffer.MemoryCopy(pSrc, (byte*)_vkUploadStagingMapped + stagingOffset, tex.ByteSize, tex.ByteSize);
            }

            var range = new VkImageSubresourceRange { aspectMask = 1, baseMipLevel = 0, levelCount = 1, baseArrayLayer = 0, layerCount = 1 };
            var toDst = new VkImageMemoryBarrier { sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, dstAccessMask = 0x1000, oldLayout = 0, newLayout = 7 /* TRANSFER_DST_OPTIMAL */, srcQueueFamilyIndex = ~0u, dstQueueFamilyIndex = ~0u, image = _vkImages[t], subresourceRange = range };
            _vkCmdPipelineBarrier(cmd, 1 /* TOP_OF_PIPE */, 0x1000 /* TRANSFER */, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &toDst);

            var copyReg = new VkBufferImageCopy { bufferOffset = stagingOffset, imageSubresource = new VkImageSubresourceLayers { aspectMask = 1, mipLevel = 0, baseArrayLayer = 0, layerCount = 1 }, imageExtent = new VkExtent3D { width = (uint)tex.Width, height = (uint)tex.Height, depth = 1 } };
            _vkCmdCopyBufferToImage(cmd, _vkUploadStagingBuf, _vkImages[t], 7, 1, &copyReg);

            var toShader = new VkImageMemoryBarrier { sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, srcAccessMask = 0x1000, dstAccessMask = 0x20, oldLayout = 7, newLayout = 5 /* SHADER_READ_ONLY_OPTIMAL */, srcQueueFamilyIndex = ~0u, dstQueueFamilyIndex = ~0u, image = _vkImages[t], subresourceRange = range };
            _vkCmdPipelineBarrier(cmd, 0x1000, 0x80 /* FRAGMENT_SHADER */, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &toShader);

            stagingOffset = AlignUp(stagingOffset + tex.ByteSize, VkStagingOffsetAlignment);
        }

        // Update descriptor sets owned by this frame slot only (avoids VUID-vkUpdateDescriptorSets-dstSet-00314).
        int slotBase = slot * MaxTextures;
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (int t = 0; t < MaxTextures; t++)
        {
            ulong view = _vkImageViews[t] != 0 ? _vkImageViews[t] : _vkImageViews[0];
            if (view == 0) continue;
            ulong dstSet = _vkTexDescSets[slotBase + t];
            var bufInfo = new VkDescriptorBufferInfo { buffer = _vkInstanceBuffers[slot], offset = 0, range = (ulong)sizeof(SpriteInstanceData) * (ulong)_maxInstances };
            var imgInfo = new VkDescriptorImageInfo { sampler = _vkSampler, imageView = view, imageLayout = 5 /* SHADER_READ_ONLY_OPTIMAL */ };
            writes[0] = new VkWriteDescriptorSet { sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = dstSet, dstBinding = 0, descriptorCount = 1, descriptorType = 7, pBufferInfo = &bufInfo };
            writes[1] = new VkWriteDescriptorSet { sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = dstSet, dstBinding = 1, descriptorCount = 1, descriptorType = 1, pImageInfo = &imgInfo };
            _vkUpdateDescriptorSets(_vkDevice, 2, writes, 0, IntPtr.Zero);
        }

        ulong fb = GetOrCreateVkFramebuffer(target.ViewOrLayoutHandle, (uint)target.Width, (uint)target.Height);
        var clearVal = new VkClearValue { r = _clearColor.R / 255f, g = _clearColor.G / 255f, b = _clearColor.B / 255f, a = _clearColor.A / 255f };
        var rpBegin = new VkRenderPassBeginInfo
        {
            sType = VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO,
            renderPass = _vkRenderPass,
            framebuffer = fb,
            renderArea = new VkRect2D { offset = default, extent = new VkExtent2D { width = (uint)target.Width, height = (uint)target.Height } },
            clearValueCount = 1,
            pClearValues = &clearVal
        };
        _vkCmdBeginRenderPass(cmd, &rpBegin, 0 /* INLINE */);

        if (_frameInstanceCount > 0)
        {
            _vkCmdBindPipeline(cmd, 0 /* GRAPHICS */, _vkPipeline);
            var vp = new VkViewport { x = 0, y = 0, width = target.Width, height = target.Height, minDepth = 0f, maxDepth = 1f };
            var sc = new VkRect2D { offset = default, extent = new VkExtent2D { width = (uint)target.Width, height = (uint)target.Height } };
            _vkCmdSetViewport(cmd, 0, 1, &vp);
            _vkCmdSetScissor(cmd, 0, 1, &sc);

            // Batch consecutive runs sharing the same TextureIndex (works with zero optional Vulkan indexing features)
            var push = new SpritePushConstants { ViewProj = BuildOrthoViewProj(), BaseInstance = 0 };
            int runStart = 0;
            while (runStart < _frameInstanceCount)
            {
                uint texIdx = Math.Min(_frameInstances[runStart].TextureIndex, (uint)(MaxTextures - 1));
                int runEnd = runStart + 1;
                while (runEnd < _frameInstanceCount && Math.Min(_frameInstances[runEnd].TextureIndex, (uint)(MaxTextures - 1)) == texIdx)
                {
                    runEnd++;
                }

                ulong ds = _vkTexDescSets[slotBase + (int)texIdx];
                _vkCmdBindDescriptorSets(cmd, 0, _vkPipelineLayout, 0, 1, &ds, 0, null);
                push.BaseInstance = (uint)runStart;
                _vkCmdPushConstants(cmd, _vkPipelineLayout, 1 /* VERTEX */, 0, (uint)sizeof(SpritePushConstants), &push);
                _vkCmdDraw(cmd, 6, (uint)(runEnd - runStart), 0, 0);

                runStart = runEnd;
            }
        }

        _vkCmdEndRenderPass(cmd);
        ThrowVk(_vkEndCommandBuffer(cmd), "vkEndCommandBuffer");

        ulong waitSem = (ulong)target.WaitSemaphore;
        ulong sigSem = (ulong)target.SignalSemaphore;
        uint waitStage = 0x400; // COLOR_ATTACHMENT_OUTPUT
        var submitInfo = new VkSubmitInfo
        {
            sType = VK_STRUCTURE_TYPE_SUBMIT_INFO,
            waitSemaphoreCount = waitSem != 0 ? 1u : 0u,
            pWaitSemaphores = &waitSem,
            pWaitDstStageMask = &waitStage,
            commandBufferCount = 1,
            pCommandBuffers = &cmd,
            signalSemaphoreCount = sigSem != 0 ? 1u : 0u,
            pSignalSemaphores = &sigSem
        };
        ThrowVk(_vkQueueSubmit(_vkQueue, 1, &submitInfo, fence), "vkQueueSubmit");
        _vkFrameSlot = (slot + 1) % VkFramesInFlight;
    }

    private static ulong AlignUp(ulong value, ulong alignment)
    {
        ulong mask = alignment - 1;
        return checked((value + mask) & ~mask);
    }

    private void WaitPeerVkFences(int currentSlot)
    {
        for (int i = 0; i < _vkFences.Length; i++)
        {
            if (i == currentSlot || _vkFences[i] == 0) continue;
            ulong f = _vkFences[i];
            ThrowVk(_vkWaitForFences(_vkDevice, 1, &f, 1, ulong.MaxValue), "vkWaitForFences(peer)");
        }
    }

    private ulong GetOrCreateVkFramebuffer(IntPtr imageViewHandle, uint width, uint height)
    {
        if (_vkFramebuffers.TryGetValue(imageViewHandle, out ulong existing)) return existing;
        ulong view = (ulong)imageViewHandle;
        var info = new VkFramebufferCreateInfo { sType = VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO, renderPass = _vkRenderPass, attachmentCount = 1, pAttachments = &view, width = width, height = height, layers = 1 };
        ThrowVk(_vkCreateFramebuffer(_vkDevice, &info, IntPtr.Zero, out ulong fb), "vkCreateFramebuffer");
        _vkFramebuffers[imageViewHandle] = fb;
        return fb;
    }

    private void DestroyVulkanFramebuffers()
    {
        if (_vkDevice == IntPtr.Zero || _vkDestroyFramebuffer == null) return;
        _vkDeviceWaitIdle(_vkDevice);
        foreach (ulong fb in _vkFramebuffers.Values)
        {
            if (fb != 0) _vkDestroyFramebuffer(_vkDevice, fb, IntPtr.Zero);
        }
        _vkFramebuffers.Clear();
    }

    private void CreateVkBuffer(ulong size, uint usage, uint memProps, out ulong buffer, out ulong memory, out void* mapped)
    {
        var info = new VkBufferCreateInfo { sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, size = size, usage = usage, sharingMode = 0 };
        ThrowVk(_vkCreateBuffer(_vkDevice, &info, IntPtr.Zero, out buffer), "vkCreateBuffer");
        _vkGetBufferMemoryRequirements(_vkDevice, buffer, out VkMemoryRequirements req);
        uint memType = FindVkMemoryType(req.memoryTypeBits, memProps);
        var alloc = new VkMemoryAllocateInfo { sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, allocationSize = req.size, memoryTypeIndex = memType };
        ThrowVk(_vkAllocateMemory(_vkDevice, &alloc, IntPtr.Zero, out memory), "vkAllocateMemory");
        ThrowVk(_vkBindBufferMemory(_vkDevice, buffer, memory, 0), "vkBindBufferMemory");
        ThrowVk(_vkMapMemory(_vkDevice, memory, 0, size, 0, out mapped), "vkMapMemory");
    }

    private uint FindVkMemoryType(uint typeFilter, uint properties)
    {
        VkPhysicalDeviceMemoryProperties mp;
        _vkGetPhysicalDeviceMemoryProperties(_vkPhysDevice, &mp);
        VkMemoryType* types = &mp.mt0;
        for (uint i = 0; i < mp.memoryTypeCount && i < 32; i++)
        {
            if ((typeFilter & (1u << (int)i)) != 0 && (types[i].propertyFlags & properties) == properties)
                return i;
        }
        throw new InvalidOperationException($"Failed to find Vulkan memory type with flags 0x{properties:X}.");
    }

    private IntPtr GetVkProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* pName = utf8)
        {
            IntPtr fn = _vkGetDeviceProcAddr(_vkDevice, pName);
            if (fn == IntPtr.Zero) throw new PlatformNotSupportedException($"Vulkan proc '{name}' unavailable.");
            return fn;
        }
    }

    private static bool TryLoadVulkanLoader(out IntPtr handle)
    {
        if (OperatingSystem.IsWindows()) return NativeLibrary.TryLoad("vulkan-1.dll", out handle);
        if (OperatingSystem.IsLinux()) return NativeLibrary.TryLoad("libvulkan.so.1", out handle) || NativeLibrary.TryLoad("libvulkan.so", out handle);
        handle = IntPtr.Zero;
        return false;
    }

    private static void ThrowVk(int res, string site)
    {
        if (res != VK_SUCCESS) throw new InvalidOperationException($"Vulkan {site} failed with VkResult {res}.");
    }

    private void DisposeVulkan()
    {
        if (_vkDevice != IntPtr.Zero && _vkDeviceWaitIdle != null)
        {
            try { _vkDeviceWaitIdle(_vkDevice); } catch { }
        }
        DestroyVulkanFramebuffers();
        for (int i = 0; i < MaxTextures; i++)
        {
            if (_vkImageViews[i] != 0) { _vkDestroyImageView(_vkDevice, _vkImageViews[i], IntPtr.Zero); _vkImageViews[i] = 0; }
            if (_vkImages[i] != 0) { _vkDestroyImage(_vkDevice, _vkImages[i], IntPtr.Zero); _vkImages[i] = 0; }
            if (_vkImageMemories[i] != 0) { _vkFreeMemory(_vkDevice, _vkImageMemories[i], IntPtr.Zero); _vkImageMemories[i] = 0; }
        }
        if (_vkUploadStagingBuf != 0)
        {
            _vkUnmapMemory(_vkDevice, _vkUploadStagingMem);
            _vkDestroyBuffer(_vkDevice, _vkUploadStagingBuf, IntPtr.Zero);
            _vkFreeMemory(_vkDevice, _vkUploadStagingMem, IntPtr.Zero);
            _vkUploadStagingBuf = 0;
        }
        for (int i = 0; i < _vkInstanceBuffers.Length; i++)
        {
            if (_vkInstanceBuffers[i] != 0) { _vkUnmapMemory(_vkDevice, _vkInstanceMemories[i]); _vkDestroyBuffer(_vkDevice, _vkInstanceBuffers[i], IntPtr.Zero); _vkFreeMemory(_vkDevice, _vkInstanceMemories[i], IntPtr.Zero); }
            if (_vkFences[i] != 0) _vkDestroyFence(_vkDevice, _vkFences[i], IntPtr.Zero);
        }
        if (_vkPipeline != 0) _vkDestroyPipeline(_vkDevice, _vkPipeline, IntPtr.Zero);
        if (_vkPipelineLayout != 0) _vkDestroyPipelineLayout(_vkDevice, _vkPipelineLayout, IntPtr.Zero);
        if (_vkRenderPass != 0) _vkDestroyRenderPass(_vkDevice, _vkRenderPass, IntPtr.Zero);
        if (_vkDescPool != 0) _vkDestroyDescriptorPool(_vkDevice, _vkDescPool, IntPtr.Zero);
        if (_vkDescSetLayout != 0) _vkDestroyDescriptorSetLayout(_vkDevice, _vkDescSetLayout, IntPtr.Zero);
        if (_vkSampler != 0) _vkDestroySampler(_vkDevice, _vkSampler, IntPtr.Zero);
        if (_vkCmdPool != 0) _vkDestroyCommandPool(_vkDevice, _vkCmdPool, IntPtr.Zero);
        if (_vkLib != IntPtr.Zero) { NativeLibrary.Free(_vkLib); _vkLib = IntPtr.Zero; }
    }
}
